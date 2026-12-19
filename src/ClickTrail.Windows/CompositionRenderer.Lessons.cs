using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Scenes and marks for teaching code: a terminal that types its commands and prints their output in time with the
/// words, a memory diagram of the stack and heap, a change to code shown line by line, countdowns on any scene, and
/// key terms shown the first time they are said.
/// </summary>
public sealed partial class CompositionRenderer
{
    // Colours that stay apart for viewers who see colour differently: blue and orange, never red against green, and
    // always with a sign (✓, ✗, a line through) as well.
    private static readonly Color Added = Color.FromRgb(0x3B, 0x82, 0xF6);
    private static readonly Color Removed = Color.FromRgb(0xF9, 0x73, 0x16);
    private static readonly Color Amber = Color.FromRgb(0xFB, 0xBF, 0x24);

    // Tags that keep laid-out terminal text apart from code drawn in the same words.
    private static readonly HashSet<string> TerminalDark = new(), TerminalLight = new(), PromptDark = new(), PromptLight = new();

    /// <summary>The width of one character of the terminal's font at <paramref name="size"/>.</summary>
    private double CharWidth(double size)
    {
        if (_charWidths.TryGetValue(size, out var w)) return w;
        var t = Text("0000000000", size, Brushes.White, PlainCode, 100000, 1);
        return _charWidths[size] = t.WidthIncludingTrailingWhitespace / 10;
    }

    private readonly Dictionary<double, double> _charWidths = new();

    // ------------------------------------------------------------------ terminal

    /// <summary>
    /// A console window: each command typed after the prompt with key sounds, then its output printed a few lines at a
    /// time; lines scroll up as a real console's do. Lines in focus are marked (a tint, an outline and a bar) and,
    /// when asked, brought closer so a few lines fill the window.
    /// </summary>
    private void DrawTerminal(DrawingContext dc, int index, Scene s, double local)
    {
        if (_timeline.Lesson(index) is not { } plan) return;
        bool light = string.Equals(s.Theme, "light", StringComparison.OrdinalIgnoreCase);
        var back = light ? Color.FromRgb(0xFA, 0xFA, 0xFA) : Color.FromRgb(0x0C, 0x0C, 0x0C);
        var ink = light ? Color.FromRgb(0x1F, 0x23, 0x28) : Color.FromRgb(0xD4, 0xD4, 0xD4);
        var promptInk = light ? Color.FromRgb(0x05, 0x50, 0xAE) : Accent;
        var area = ContentArea();
        double titleBar = 44 * U, corner = 8 * U, pad = 22 * U;
        var panel = area;
        DrawWindowShadow(dc, panel, corner);
        dc.PushClip(new RectangleGeometry(panel, corner, corner));
        dc.DrawRectangle(new SolidColorBrush(light ? Color.FromRgb(0xEE, 0xEE, 0xEE) : Color.FromRgb(0x1F, 0x1F, 0x1F)), null, panel);
        var screen = new Rect(panel.X, panel.Y + titleBar, panel.Width, panel.Height - titleBar);
        dc.DrawRectangle(new SolidColorBrush(back), null, screen);
        // Title bar: a small console sign and the title; the window buttons on the right.
        var chrome = light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Color.FromRgb(0xE8, 0xE8, 0xE8);
        var sign = new Rect(panel.X + 16 * U, panel.Y + (titleBar - 20 * U) / 2, 26 * U, 20 * U);
        dc.DrawRoundedRectangle(new SolidColorBrush(light ? Color.FromRgb(0x33, 0x33, 0x33) : Color.FromRgb(0x0C, 0x0C, 0x0C)),
            new Pen(new SolidColorBrush(Color.FromArgb(0x60, chrome.R, chrome.G, chrome.B)), 1 * U), sign, 3 * U, 3 * U);
        var signPen = new Pen(Brushes.White, 1.6 * U);
        dc.DrawLine(signPen, new Point(sign.X + 5 * U, sign.Y + 6 * U), new Point(sign.X + 10 * U, sign.Y + 10 * U));
        dc.DrawLine(signPen, new Point(sign.X + 10 * U, sign.Y + 10 * U), new Point(sign.X + 5 * U, sign.Y + 14 * U));
        dc.DrawLine(signPen, new Point(sign.X + 12 * U, sign.Y + 15 * U), new Point(sign.X + 19 * U, sign.Y + 15 * U));
        var title = Text(s.Title is { Length: > 0 } n ? TitleMarks.Plain(n) : "Terminal", 20 * U, new SolidColorBrush(chrome), Regular, panel.Width * 0.6, 1);
        dc.DrawText(title, new Point(sign.Right + 12 * U, panel.Y + (titleBar - title.Height) / 2));
        var glyph = new Pen(new SolidColorBrush(chrome), 1.4 * U);
        double bw = 46 * U, cy = panel.Y + titleBar / 2, bx = panel.Right - bw * 3 + bw / 2;
        dc.DrawLine(glyph, new Point(bx - 6 * U, cy), new Point(bx + 6 * U, cy));
        bx += bw;
        dc.DrawRectangle(null, glyph, new Rect(bx - 6 * U, cy - 6 * U, 12 * U, 12 * U));
        bx += bw;
        dc.DrawLine(glyph, new Point(bx - 6 * U, cy - 6 * U), new Point(bx + 6 * U, cy + 6 * U));
        dc.DrawLine(glyph, new Point(bx - 6 * U, cy + 6 * U), new Point(bx + 6 * U, cy - 6 * U));

        // Text large enough to read on a phone: lines wrap at the window's edge rather than shrink.
        int longest = plan.Rows.Count == 0 ? 40 : plan.Rows.Max(r => r.Prompt.Length + r.Text.Length);
        double size = 30 * U;
        int Columns(double at) => Math.Max(20, (int)((screen.Width - 2 * pad) / CharWidth(at)));
        while (size > 24 * U && Columns(size) < Math.Min(longest, 90)) size -= 1 * U;
        int cols = Columns(size);
        double charW = CharWidth(size), lineH = size * 1.45;
        int rows = Math.Max(3, (int)((screen.Height - 2 * pad) / lineH));

        // Each line as it shows now: a command line grows as it is typed (and wraps as it grows).
        var visual = new List<(int Row, string Prompt, string Text, double Arrive)>();
        int caretRow = -1;
        for (int ri = 0; ri < plan.Rows.Count; ri++)
        {
            var row = plan.Rows[ri];
            if (local < row.Appear && !_poster) break;
            string typed = row.Text;
            if (row.Line == 0 && !_poster)
            {
                double f = row.TypeEnd > row.TypeStart ? Math.Clamp((local - row.TypeStart) / (row.TypeEnd - row.TypeStart), 0, 1) : local >= row.TypeEnd ? 1 : 0;
                typed = row.Text[..(int)Math.Round(row.Text.Length * f)];
                if (f < 1 || row.Step < 0 || ri == plan.Rows.Count - 1 || plan.Rows[ri + 1].Appear > local) caretRow = ri;
            }
            string full = row.Prompt + typed;
            int pieces = Math.Max(1, (full.Length + cols - 1) / cols);
            for (int k = 0; k < pieces; k++)
            {
                int from = k * cols, to = Math.Min(full.Length, from + cols);
                string prompt = from < row.Prompt.Length ? row.Prompt[from..Math.Min(row.Prompt.Length, to)] : "";
                string text = full[Math.Max(from, row.Prompt.Length)..Math.Max(to, row.Prompt.Length)];
                double arrive = row.Line == 0 && k > 0 && row.Text.Length > 0
                    ? row.TypeStart + (from - row.Prompt.Length) / (double)row.Text.Length * (row.TypeEnd - row.TypeStart)
                    : row.Appear;
                visual.Add((ri, prompt, text, arrive));
            }
        }
        // In focus now: the newest span that has begun and not ended, faded in and out.
        FocusSpan? focus = null;
        double focusShown = 0;
        foreach (var f in plan.Focus)
        {
            double inside = Math.Min(Math.Clamp((local - f.Start) / 0.35, 0, 1), double.IsPositiveInfinity(f.End) ? 1 : Math.Clamp((f.End - local) / 0.35, 0, 1));
            if (inside > 0) (focus, focusShown) = (f, inside);
        }
        var mine = focus is null ? new List<int>()
            : Enumerable.Range(0, visual.Count).Where(i => visual[i].Row >= focus.From && visual[i].Row <= focus.To).ToList();

        // Scrolled so the newest line is on the window, the lines gliding up as each arrives. Lines in focus that have
        // gone up out of the window are scrolled back to, as one scrolls back up a console to read them.
        double arrived = _poster ? visual.Count : visual.Sum(v => VideoPlan.Ease(Math.Clamp((local - v.Arrive) / 0.12, 0, 1)));
        double offset = Math.Max(0, arrived - rows);
        if (mine.Count > 0)
        {
            double lowest = Math.Max(0, mine[^1] + 2 - rows), highest = Math.Max(0, mine[0] - 1);
            double want = lowest > highest ? highest : Math.Clamp(offset, lowest, highest);
            offset += (want - offset) * VideoPlan.Ease(focusShown);
        }
        double top = screen.Y + pad;
        double Y(int v) => top + (v - offset) * lineH;
        Rect? focusBox = null;
        if (mine.Count > 0)
        {
            double widest = mine.Max(i => (visual[i].Prompt.Length + visual[i].Text.Length) * charW);
            focusBox = new Rect(screen.X + pad - 10 * U, Y(mine[0]) - size * 0.15, Math.Min(screen.Width - pad, widest + 20 * U), mine.Count * lineH);
        }

        dc.PushClip(new RectangleGeometry(screen));
        bool zoomed = focusBox is { } zb && focus!.Zoom && focusShown > 0;
        if (zoomed)
        {
            var box = focusBox!.Value;
            double z = Math.Clamp(Math.Min(screen.Height * 0.62 / box.Height, screen.Width * 0.92 / box.Width), 1, 2.6), wide = box.Width;
            // Brought only as close as lets every line then in view fit across the window: a long command above the
            // line in focus is not cut off at the edge. (Closer shows fewer lines, so a few tries settle it.)
            for (int pass = 0; pass < 4; pass++)
            {
                double half = screen.Height / (2 * z), mid = box.Y + box.Height / 2;
                wide = box.Width;
                for (int v = 0; v < visual.Count; v++)
                    if (Y(v) + lineH > mid - half && Y(v) < mid + half)
                        wide = Math.Max(wide, (visual[v].Prompt.Length + visual[v].Text.Length) * charW + 20 * U);
                double fits = Math.Max(1, Math.Min(z, screen.Width * 0.92 / wide));
                if (fits >= z - 0.001) break;
                z = fits;
            }
            double k = VideoPlan.Ease(focusShown);
            double scale = 1 + (z - 1) * k;
            // Centred on the lines in view across, and on the lines in focus up and down.
            var from = new Point(box.X + wide / 2, box.Y + box.Height / 2);
            var to = new Point(from.X + (screen.X + screen.Width / 2 - from.X) * k, from.Y + (screen.Y + screen.Height / 2 - from.Y) * k);
            var move = new TransformGroup();
            move.Children.Add(new TranslateTransform(-from.X, -from.Y));
            move.Children.Add(new ScaleTransform(scale, scale));
            move.Children.Add(new TranslateTransform(to.X, to.Y));
            dc.PushTransform(move);
        }
        if (focusBox is { } marked) DrawLineMark(dc, marked, focusShown, light);
        var textTag = light ? TerminalLight : TerminalDark;
        var promptTag = light ? PromptLight : PromptDark;
        // Brought closer, a few lines above the window's top can come into view too.
        for (int v = Math.Max(0, (int)Math.Floor(offset) - (zoomed ? rows : 1)); v < visual.Count; v++)
        {
            double y = Y(v);
            if (y > screen.Bottom) break;
            var (_, prompt, text, _) = visual[v];
            double x = screen.X + pad;
            if (prompt.Length > 0)
                x = DrawLaid(dc, Laid((prompt, size, false, promptTag), () => [(TerminalText(prompt, size, promptInk), 0)]), new Point(x, y));
            if (text.Length > 0)
                x = DrawLaid(dc, Laid((text, size, false, textTag), () => [(TerminalText(text, size, ink), 0)]), new Point(x, y));
            // The caret blinks where the next letter goes.
            if (v == visual.Count - 1 && caretRow == visual[v].Row && ((int)(local * 2.5) % 2 == 0 || _poster))
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xC0, ink.R, ink.G, ink.B)), null, new Rect(x + 1 * U, y + size * 0.1, charW * 0.9, size * 1.15));
        }
        if (zoomed) dc.Pop();
        dc.Pop();
        dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(light ? Color.FromRgb(0xC8, 0xC8, 0xC8) : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1.2 * U), panel, corner, corner);
    }

    private static FormattedText TerminalText(string text, double size, Color colour)
    {
        var t = Text(text, size, new SolidColorBrush(colour), PlainCode, 100000, 1);
        t.Trimming = TextTrimming.None;
        return t;
    }

    /// <summary>
    /// Lines marked for the eye: a soft tint, an outline and a bar at the left, so the mark never rests on colour alone.
    /// </summary>
    private void DrawLineMark(DrawingContext dc, Rect box, double shown, bool light)
    {
        var tint = light ? Color.FromArgb((byte)(0xC0 * shown), 0xFF, 0xF1, 0xB8) : Color.FromArgb((byte)(0x40 * shown), Amber.R, Amber.G, Amber.B);
        var edge = light ? Color.FromArgb((byte)(255 * shown), 0xB4, 0x83, 0x09) : Color.FromArgb((byte)(255 * shown), Amber.R, Amber.G, Amber.B);
        dc.DrawRoundedRectangle(new SolidColorBrush(tint), new Pen(new SolidColorBrush(edge), 2 * U), box, 6 * U, 6 * U);
        dc.DrawRoundedRectangle(new SolidColorBrush(edge), null, new Rect(box.X, box.Y, 6 * U, box.Height), 3 * U, 3 * U);
    }

    // ------------------------------------------------------------------ memory

    private readonly Dictionary<Scene, (IReadOnlyList<MemoryState> States, IReadOnlyList<string> Places)> _memory = new();

    /// <summary>
    /// The stack and the heap as a line of code leaves them: frames with their variables on the left (the newest on
    /// top), objects on the right in places they keep, arrows from references to the objects they point at, a crossed
    /// box for null. What changed in a step flashes with an outline; new objects pop in; objects let go fade out.
    /// With code, the code is beside the diagram with the line just run marked.
    /// </summary>
    private void DrawMemory(DrawingContext dc, int index, Scene s, double local)
    {
        if (_timeline.Lesson(index) is not { } plan || s.Steps.Count == 0) return;
        if (!_memory.TryGetValue(s, out var known))
        {
            var all = MemoryState.Of(s);
            _memory[s] = known = (all, MemoryState.Places(all));
        }
        var (states, places) = known;
        int k = _poster ? states.Count - 1 : plan.StepAt(local);
        double since = _poster ? 10 : local - plan.Steps[k];
        var state = states[k];
        var before = k > 0 ? states[k - 1] : null;
        var area = ContentArea();
        var note = s.Steps[k].Note;
        double noteRoom = s.Steps.Any(x => x.Note is { Length: > 0 }) ? 70 * U : 0;
        var whole = area;
        Rect? codePanel = null;
        if (s.Code is { Length: > 0 })
        {
            var codeBox = new Rect(area.X, area.Y, area.Width * 0.36, area.Height - noteRoom);
            codePanel = DrawCodeBeside(dc, s, codeBox, s.Steps[k].CodeLine, since);
            area = new Rect(codeBox.Right + 40 * U, area.Y, area.Right - codeBox.Right - 40 * U, area.Height);
        }
        var label = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
        double head = 44 * U;
        var stackBox = new Rect(area.X, area.Y + head, area.Width * 0.42, area.Height - head - noteRoom);
        var heapBox = new Rect(stackBox.Right + 50 * U, stackBox.Y, area.Right - stackBox.Right - 50 * U, stackBox.Height);

        // One size for every step, so nothing jumps: the most rows the stack and the heap ever hold must fit.
        int stackRows = Math.Max(1, states.Max(x => x.Stack.Sum(f => f.Variables.Count + 1)));
        int heapCols = places.Count > 4 ? 2 : 1;
        int heapRowsEach = Math.Max(1, states.SelectMany(x => x.Heap).Select(o => Math.Max(1, o.Fields.Count + (o.Value is null ? 0 : 1)) + 1).DefaultIfEmpty(2).Max());
        int heapSlots = (places.Count + heapCols - 1) / heapCols;
        double fit = Math.Min(1, Math.Min(stackBox.Height / (stackRows * 48 * U + states.Max(x => x.Stack.Count) * 14 * U),
            heapBox.Height / Math.Max(1, heapSlots * (heapRowsEach * 48 * U + 24 * U))));
        double rowH = 48 * U * fit, font = 25 * U * fit, gap = 14 * U * fit;
        double slotW = (heapBox.Width - (heapCols - 1) * 30 * U) / heapCols, slotH = heapRowsEach * rowH + 24 * U * fit;

        // The diagram is as tall as the most it ever holds, and sits in the middle of its side, level with the code:
        // the same place at every step, so nothing jumps.
        double tallest = states.Max(x => x.Stack.Sum(f => rowH * (f.Variables.Count + 1) + gap)) - gap;
        double block = Math.Min(stackBox.Height, Math.Max(tallest, heapSlots * slotH - 24 * U * fit));
        double groupTop = area.Y + Math.Max(0, (area.Height - noteRoom - head - block) / 2);
        stackBox = new Rect(stackBox.X, groupTop + head, stackBox.Width, block);
        heapBox = new Rect(heapBox.X, groupTop + head, heapBox.Width, block);
        foreach (var (word, box) in new[] { ("STACK", stackBox), ("HEAP", heapBox) })
        {
            var t = Text(word, 22 * U, label, Bold, box.Width, 1);
            dc.DrawText(t, new Point(box.X, groupTop + (head - t.Height) / 2 - 4 * U));
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0x94, 0xA3, 0xB8)), 1.5 * U), new Point(box.X, groupTop + head - 8 * U), new Point(box.Right, groupTop + head - 8 * U));
        }

        // Where each cell's value sits (for arrows), by frame and name or object and field.
        var cellAt = new Dictionary<string, Rect>(StringComparer.Ordinal);
        var objectAt = new Dictionary<string, Rect>(StringComparer.Ordinal);
        var drawLater = new List<Action>();
        bool Changed(string key, string shown, IEnumerable<(string Key, string Shown)> old) =>
            before is not null && !old.Any(o => o.Key == key && o.Shown == shown);
        var oldCells = before is null ? new List<(string, string)>()
            : Cells(before).Select(x => (x.Key, x.Cell.Shown)).Concat(before.Heap.Select(o => ("h:" + o.Id + ".=", o.Value ?? ""))).ToList();
        double flash = before is null ? 0 : Math.Clamp(1 - (since - 1.2) / 0.6, 0, 1);

        // The stack, from the top down, as teaching diagrams draw it: the first frame at the top, each called one
        // below it. A frame given a new variable grows downward, so nothing above it moves.
        double y = stackBox.Y;
        for (int fi = 0; fi < state.Stack.Count; fi++)
        {
            var frame = state.Stack[fi];
            var keys = Named(frame.Variables, FramePrefix(fi, frame)).ToList();
            double h = rowH * (frame.Variables.Count + 1);
            var box = new Rect(stackBox.X, y, stackBox.Width, h);
            y += h;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0F, 0x17, 0x2A)), new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0x94, 0xA3, 0xB8)), 1.5 * U), box, 8 * U, 8 * U);
            var name = Text(frame.Name, font, new SolidColorBrush(Accent), Bold, box.Width - 24 * U, 1);
            dc.DrawText(name, new Point(box.X + 14 * U, box.Y + (rowH - name.Height) / 2));
            for (int v = 0; v < frame.Variables.Count; v++)
            {
                var cell = frame.Variables[v];
                var row = new Rect(box.X, box.Y + rowH * (v + 1), box.Width, rowH);
                string key = keys[v].Key;
                DrawCell(dc, cell, row, font, Changed(key, cell.Shown, oldCells) ? flash : 0, cellAt, key);
            }
            y += gap;
        }

        // The heap: each object in its own place, kept from step to step.
        Rect Slot(string id)
        {
            int p = places.ToList().IndexOf(id);
            return new Rect(heapBox.X + p % heapCols * (slotW + 30 * U), heapBox.Y + p / heapCols * slotH, slotW, slotH - 24 * U * fit);
        }
        var shownObjects = state.Heap.Select(o => (o, Fading: false)).ToList();
        if (before is not null && since < 0.6)
            shownObjects.AddRange(before.Heap.Where(o => state.Heap.All(n => n.Id != o.Id)).Select(o => (o, Fading: true)));
        foreach (var (o, fading) in shownObjects)
        {
            bool fresh = before is not null && before.Heap.All(x => x.Id != o.Id);
            double appear = fading ? 1 - Math.Clamp(since / 0.6, 0, 1) : fresh ? VideoPlan.Ease(Math.Clamp(since / 0.35, 0, 1)) : 1;
            if (appear <= 0) continue;
            var slot = Slot(o.Id);
            int lines = Math.Max(1, o.Fields.Count + (o.Value is null ? 0 : 1));
            var box = new Rect(slot.X, slot.Y, slot.Width, rowH * (lines + 1));
            objectAt[o.Id] = box;
            double grow = fresh ? 0.85 + 0.15 * appear : 1;
            dc.PushOpacity(appear);
            dc.PushTransform(new ScaleTransform(grow, grow, box.X + box.Width / 2, box.Y + box.Height / 2));
            var edge = fading ? new Pen(new SolidColorBrush(Color.FromArgb(0xA0, 0x94, 0xA3, 0xB8)), 1.5 * U) { DashStyle = DashStyles.Dash }
                : new Pen(new SolidColorBrush(Color.FromArgb(0x90, Added.R, Added.G, Added.B)), 1.8 * U);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0F, 0x17, 0x2A)), edge, box, 8 * U, 8 * U);
            var type = Text(o.Type, font, new SolidColorBrush(Color.FromRgb(0x93, 0xC5, 0xFD)), Bold, box.Width - 24 * U, 1);
            dc.DrawText(type, new Point(box.X + 14 * U, box.Y + (rowH - type.Height) / 2));
            int r = 1;
            if (o.Value is { } value)
            {
                var row = new Rect(box.X, box.Y + rowH, box.Width, rowH);
                string key = "h:" + o.Id + ".=";
                DrawCell(dc, new MemoryCell { Name = "", Value = value }, row, font, !fading && Changed(key, value, oldCells) && !fresh ? flash : 0, null, key);
                r++;
            }
            foreach (var (cell, key) in Named(o.Fields, "h:" + o.Id + "."))
            {
                var row = new Rect(box.X, box.Y + rowH * r++, box.Width, rowH);
                DrawCell(dc, cell, row, font, !fading && Changed(key, cell.Shown, oldCells) && !fresh ? flash : 0, fading ? null : cellAt, key);
            }
            dc.Pop();
            dc.Pop();
        }

        // Arrows from each reference to its object, drawn over the boxes; a new or moved one grows in.
        foreach (var (key, cell) in Cells(state))
        {
            if (!cell.IsReference || cell.IsNull || !cellAt.TryGetValue(key, out var from) || !objectAt.TryGetValue(cell.Ref!, out var to)) continue;
            bool moved = before is not null && Changed(key, cell.Shown, oldCells);
            double grow = moved ? VideoPlan.Ease(Math.Clamp(since / 0.45, 0, 1)) : 1;
            var start = new Point(from.X + from.Width / 2, from.Y + from.Height / 2);
            // Into the object's side as nearly level with the reference as the object allows: a curve up to its top
            // corner would cut across the values above the reference.
            double top = to.Y + rowH / 2, level = Math.Clamp(start.Y, top, Math.Max(top, to.Bottom - rowH / 2));
            var end = to.X > start.X ? new Point(to.X, level) : new Point(to.Right, level);
            DrawReference(dc, start, end, grow, moved && flash > 0);
        }

        if (note is { Length: > 0 } words)
        {
            double a = _poster ? 1 : Math.Clamp(since / 0.3, 0, 1);
            // Under the diagram and the code, across the middle, wherever they end.
            var t = Text(words, 26 * U, Brushes.White, SemiBold, whole.Width - 60 * U, 2);
            double under = Math.Max(stackBox.Bottom, codePanel?.Bottom ?? 0) + 28 * U;
            var box = new Rect(whole.X + (whole.Width - t.Width) / 2 - 22 * U, Math.Min(under, whole.Bottom - t.Height - 18 * U), t.Width + 44 * U, t.Height + 18 * U);
            dc.PushOpacity(a);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD0, 0x0B, 0x11, 0x1C)), null, box, box.Height / 2, box.Height / 2);
            dc.DrawText(t, new Point(box.X + 22 * U, box.Y + 9 * U));
            dc.Pop();
        }
    }

    /// <summary>
    /// Every variable and field of a state, each with a key naming it from step to step: a frame by its place on the
    /// stack (a method calling itself has two frames of one name), an object by its id, and a name used twice (array
    /// items with no name) by how many came before it.
    /// </summary>
    internal static IEnumerable<(string Key, MemoryCell Cell)> Cells(MemoryState state)
    {
        for (int f = 0; f < state.Stack.Count; f++)
            foreach (var (cell, key) in Named(state.Stack[f].Variables, FramePrefix(f, state.Stack[f])))
                yield return (key, cell);
        foreach (var o in state.Heap)
            foreach (var (cell, key) in Named(o.Fields, "h:" + o.Id + "."))
                yield return (key, cell);
    }

    private static string FramePrefix(int place, MemoryFrame frame) => "s:" + place.ToString(CultureInfo.InvariantCulture) + ":" + frame.Name + ".";

    private static IEnumerable<(MemoryCell Cell, string Key)> Named(List<MemoryCell> cells, string prefix)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var c in cells)
        {
            int n = seen.GetValueOrDefault(c.Name);
            seen[c.Name] = n + 1;
            yield return (c, prefix + c.Name + "#" + n.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>A variable or field: its type and name, then its value in a box (a dot for a reference, a crossed box for null).</summary>
    private void DrawCell(DrawingContext dc, MemoryCell cell, Rect row, double font, double flash, Dictionary<string, Rect>? places, string key)
    {
        // Never a box of no size, however small the rows get.
        double valueW = Math.Max(1, Math.Min(row.Width * 0.46, 220 * U)), inset = Math.Min(6 * U, row.Height / 4);
        var valueBox = new Rect(row.Right - valueW - 10 * U, row.Y + inset, valueW, Math.Max(1, row.Height - 2 * inset));
        if (cell.Name.Length > 0 || cell.Type is { Length: > 0 })
        {
            var grey = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
            double x = row.X + 14 * U;
            if (cell.Type is { Length: > 0 } type)
            {
                var t = Text(type, font * 0.85, grey, Code, row.Width * 0.3, 1);
                dc.DrawText(t, new Point(x, row.Y + (row.Height - t.Height) / 2));
                x += t.Width + 8 * U;
            }
            var n = Text(cell.Name, font, Brushes.White, Code, Math.Max(10, valueBox.X - x - 6 * U), 1);
            dc.DrawText(n, new Point(x, row.Y + (row.Height - n.Height) / 2));
        }
        else valueBox = new Rect(row.X + 14 * U, valueBox.Y, Math.Max(1, row.Width - 28 * U), valueBox.Height);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)), new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0x94, 0xA3, 0xB8)), 1 * U), valueBox, 5 * U, 5 * U);
        var mid = new Point(valueBox.X + valueBox.Width / 2, valueBox.Y + valueBox.Height / 2);
        if (cell.IsNull)
        {
            // Null: a small box crossed through, and the word.
            double r = valueBox.Height * 0.28;
            var cross = new Rect(valueBox.X + 10 * U, mid.Y - r, r * 2, r * 2);
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)), 1.6 * U);
            dc.DrawRectangle(null, pen, cross);
            dc.DrawLine(pen, cross.TopLeft, cross.BottomRight);
            dc.DrawLine(pen, cross.BottomLeft, cross.TopRight);
            var t = Text("null", font * 0.85, pen.Brush, Code, valueBox.Width, 1);
            dc.DrawText(t, new Point(cross.Right + 8 * U, mid.Y - t.Height / 2));
        }
        else if (cell.IsReference)
        {
            dc.DrawEllipse(new SolidColorBrush(Added), new Pen(Brushes.White, 1.2 * U), mid, 7 * U, 7 * U);
            if (places is not null) places[key] = valueBox;
        }
        else
        {
            var t = Text(cell.Value ?? "", font, new SolidColorBrush(Color.FromRgb(0xF2, 0xCC, 0x60)), Code, valueBox.Width - 12 * U, 1);
            dc.DrawText(t, new Point(mid.X - t.Width / 2, mid.Y - t.Height / 2));
        }
        if (flash > 0)
        {
            // What changed: a thick outline that fades, so the change is seen by its shape, not its colour alone.
            var glow = valueBox;
            glow.Inflate(3 * U, 3 * U);
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(255 * flash), Amber.R, Amber.G, Amber.B)), 3.5 * U), glow, 7 * U, 7 * U);
        }
    }

    /// <summary>A reference's arrow: a curve from the dot to the object, with a head; it grows along its way when new.</summary>
    private void DrawReference(DrawingContext dc, Point from, Point to, double grow, bool bright)
    {
        if (grow <= 0) return;
        double d = Math.Max(40 * U, Math.Abs(to.X - from.X) * 0.45);
        var c1 = new Point(from.X + (to.X >= from.X ? d : -d), from.Y);
        var c2 = new Point(to.X + (to.X >= from.X ? -d : d), to.Y);
        Point At(double t)
        {
            double u = 1 - t;
            return new Point(u * u * u * from.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * to.X,
                u * u * u * from.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * to.Y);
        }
        var path = new StreamGeometry();
        int steps = 24;
        using (var g = path.Open())
        {
            g.BeginFigure(from, false, false);
            for (int i = 1; i <= steps; i++) g.LineTo(At(grow * i / steps), true, true);
        }
        var colour = bright ? Amber : Color.FromRgb(0x93, 0xC5, 0xFD);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(colour), 2.6 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, path);
        var tip = At(grow);
        var back = At(Math.Max(0, grow - 0.04));
        var dir = tip - back;
        if (dir.Length < 0.001) return;
        dir.Normalize();
        var side = new Vector(-dir.Y, dir.X);
        var head = new StreamGeometry();
        using (var g = head.Open())
        {
            g.BeginFigure(tip, true, true);
            g.LineTo(tip - dir * 14 * U + side * 7 * U, true, true);
            g.LineTo(tip - dir * 14 * U - side * 7 * U, true, true);
        }
        dc.DrawGeometry(new SolidColorBrush(colour), null, head);
    }

    /// <summary>Code beside a diagram: a small dark editor with the line just run marked.</summary>
    private Rect DrawCodeBeside(DrawingContext dc, Scene s, Rect box, int? line, double since)
    {
        var lines = CompositionTimeline.CodeLines(s);
        int longest = Math.Max(20, lines.Max(l => l.Length) + 4);
        double size = Math.Max(12 * U, Math.Min(30 * U, Math.Min((box.Height - 60 * U) / (lines.Length * 1.5), (box.Width - 40 * U) / (longest * 0.6))));
        double lineH = size * 1.5;
        double h = Math.Min(box.Height, lines.Length * lineH + 50 * U);
        var panel = new Rect(box.X, box.Y + (box.Height - h) / 2, box.Width, h);
        dc.DrawRoundedRectangle(new SolidColorBrush(CodeBack), new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1.2 * U), panel, 8 * U, 8 * U);
        double top = panel.Y + 25 * U, x = panel.X + 20 * U + size * 0.6 * 3;
        if (line is { } n && n >= 1 && n <= lines.Length)
            DrawLineMark(dc, new Rect(panel.X + 4 * U, top + (n - 1) * lineH - size * 0.15, panel.Width - 8 * U, lineH), _poster ? 1 : Math.Clamp(since / 0.25, 0, 1), false);
        var keywords = Keywords(s.Language);
        for (int i = 0; i < lines.Length; i++)
        {
            double y = top + i * lineH;
            var digits = (i + 1).ToString(CultureInfo.InvariantCulture);
            var number = Laid(("#" + digits, size, false, null), () => [(Text(digits, size, new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), Code, 200, 1), 0)]);
            DrawLaid(dc, number, new Point(x - number.Width - size, y));
            DrawCodeLine(dc, lines[i], new Point(x, y), size, keywords);
        }
        return panel;
    }

    // ------------------------------------------------------------------ a change to code

    /// <summary>
    /// The lines of a code change: kept lines stay still; lines taken out are tinted orange, struck through and marked
    /// ✗, then close up; the new lines open one at a time, are typed in, and stay tinted blue with a ✓.
    /// </summary>
    private void DrawDiffLines(DrawingContext dc, DiffPlan plan, double local, Rect panel, double top, double codeX, double size, double lineHeight,
        bool plain, HashSet<string> keywords, int firstNumber)
    {
        double y = top;
        int number = firstNumber;
        for (int i = 0; i < plan.Lines.Count; i++)
        {
            var line = plan.Lines[i];
            double h = 1, alpha = 1, mark = 0;
            string text = line.Text;
            bool typing = false;
            if (line.Kind == DiffKind.Removed)
            {
                mark = _poster ? 0 : Math.Clamp((local - plan.ChangeAt) / CodeDiff.MarkSeconds, 0, 1);
                double close = _poster ? 1 : Math.Clamp((local - plan.CloseAt) / CodeDiff.CloseSeconds, 0, 1);
                h = 1 - VideoPlan.Ease(close);
                alpha = 1 - close;
            }
            else if (line.Kind == DiffKind.Added)
            {
                h = _poster ? 1 : VideoPlan.Ease(Math.Clamp((local - plan.Grow[i]) / CodeDiff.GrowSeconds, 0, 1));
                double from = plan.Grow[i] + CodeDiff.GrowSeconds;
                double typed = _poster ? 1 : Math.Clamp((local - from) / Math.Max(0.01, plan.Typed[i] - from), 0, 1);
                int indent = text.Length - text.TrimStart().Length;
                text = text[..(indent + (int)Math.Round((text.Length - indent) * typed))];
                typing = typed is > 0 and < 1;
            }
            if (h <= 0.001) continue;
            double rowH = lineHeight * h;
            var row = new Rect(panel.X, y - size * 0.15, panel.Width, rowH);
            dc.PushClip(new RectangleGeometry(row));
            dc.PushOpacity(alpha);
            double gutter = panel.X + 8 * U, signSize = size * 0.55, signY = y + size * 0.3;
            if (line.Kind == DiffKind.Removed && mark > 0)
            {
                var tint = plain ? Color.FromArgb((byte)(0xFF * mark), 0xFF, 0xE4, 0xCC) : Color.FromArgb((byte)(0x40 * mark), Removed.R, Removed.G, Removed.B);
                dc.DrawRectangle(new SolidColorBrush(tint), null, new Rect(panel.X, row.Y, panel.Width, lineHeight));
                var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(255 * mark), Removed.R, Removed.G, Removed.B)), 2.6 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(pen, new Point(gutter, signY), new Point(gutter + signSize, signY + signSize));
                dc.DrawLine(pen, new Point(gutter, signY + signSize), new Point(gutter + signSize, signY));
            }
            else if (line.Kind == DiffKind.Added)
            {
                double settle = _poster ? 1 : Math.Clamp((local - plan.End - 1.5) / 1.0, 0, 1);
                var tint = plain ? Color.FromRgb(0xDB, 0xEA, 0xFE) : Color.FromArgb((byte)(0x40 - 0x14 * settle), Added.R, Added.G, Added.B);
                dc.DrawRectangle(new SolidColorBrush(tint), null, new Rect(panel.X, row.Y, panel.Width, lineHeight));
                var pen = new Pen(new SolidColorBrush(Added), 2.6 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                var tick = new StreamGeometry();
                using (var g = tick.Open())
                {
                    g.BeginFigure(new Point(gutter, signY + signSize * 0.55), false, false);
                    g.LineTo(new Point(gutter + signSize * 0.38, signY + signSize * 0.92), true, true);
                    g.LineTo(new Point(gutter + signSize, signY + signSize * 0.05), true, true);
                }
                dc.DrawGeometry(null, pen, tick);
            }
            if (!plain && h >= 0.5)
            {
                var digits = number.ToString(CultureInfo.InvariantCulture);
                var laidNumber = Laid(("#" + digits, size, false, null), () => [(Text(digits, size, new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), Code, 200, 1), 0)]);
                DrawLaid(dc, laidNumber, new Point(codeX - laidNumber.Width - size, y));
            }
            if (h >= 0.5) number++;
            double endX = plain ? DrawPlainLine(dc, text, new Point(codeX, y), size) : DrawCodeLine(dc, text, new Point(codeX, y), size, keywords);
            if (line.Kind == DiffKind.Removed && mark > 0)
            {
                // The line through the words is drawn from left to right as they are marked.
                var through = new Pen(new SolidColorBrush(Removed), 2.4 * U);
                dc.DrawLine(through, new Point(codeX, y + size * 0.62), new Point(codeX + (endX - codeX) * mark, y + size * 0.62));
            }
            if (typing && ((int)(local * 2.5) % 2 == 0))
                dc.DrawRectangle(new SolidColorBrush(plain ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Accent), null, new Rect(endX + 1 * U, y + size * 0.05, (plain ? 1.6 : 2.5) * U, size * 1.2));
            dc.Pop();
            dc.Pop();
            y += rowH;
        }
    }

    // ------------------------------------------------------------------ countdowns

    /// <summary>
    /// The countdowns placed on a scene (and a question card's own ring on layouts other than the picture one, where
    /// it sits beside the words): a ring at the top right, bottom right or middle, with its own words under it.
    /// </summary>
    private void DrawCountdowns(DrawingContext dc, int index, Scene s, double seen)
    {
        foreach (var mark in _timeline.Countdowns(index))
        {
            // The picture card draws its own ring beside its words; other scenes on such a canvas still get this one.
            if (mark.Card && s.Kind == SceneKind.Card && (s.Layout ?? C.Canvas.CardLayout) == CardLayout.Picture) continue;
            double elapsed = seen - mark.Start;
            double appear = _poster ? 1
                : mark.Card ? VideoPlan.Ease(Math.Clamp((seen - 0.2) / 0.6, 0, 1))
                : VideoPlan.Ease(Math.Clamp((elapsed + 0.5) / 0.4, 0, 1)) * Math.Clamp((mark.Seconds + 1.2 - elapsed) / 0.4, 0, 1);
            if (appear <= 0) continue;
            bool middle = mark.Place == TextPlace.Center;
            double r = middle ? 150 * U : 74 * U;
            double bottom = SafeBottom - (C.Canvas.Captions ? CaptionRoom : 60 * U);
            var centre = middle
                ? new Point(_width / 2, (SafeTop + bottom) / 2 - 20 * U)
                : mark.Place is TextPlace.Top or TextPlace.TopRight
                    ? new Point(SafeRight - 60 * U - r, TopMargin(44 * U) + r)
                    : new Point(SafeRight - 60 * U - r, bottom - r - 56 * U);
            if (middle)
            {
                // Over the middle of the screen: the picture dims a little behind it, so the ring reads.
                dc.PushOpacity(appear * 0.45);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x05, 0x08, 0x10)), null, new Rect(0, 0, _width, _height));
                dc.Pop();
            }
            DrawCountdownRing(dc, mark.Seconds, _poster ? -1 : elapsed, mark.Label, centre, r, appear, middle ? _width * 0.6 : 420 * U, middle ? 30 * U : 24 * U);
        }
    }

    /// <summary>
    /// A ring that empties as the seconds tick down, the seconds left in the middle (a small pulse on each tick; for
    /// the last three, amber, a thicker ring and a stronger pulse, so the change is seen without colour too). A
    /// question mark before it starts. The words under it are its own, or ready, think, answer next.
    /// </summary>
    private void DrawCountdownRing(DrawingContext dc, double total, double elapsed, string? label, Point centre, double r, double appear, double labelWidth, double labelSize)
    {
        double left = Math.Clamp(1 - elapsed / total, 0, 1);
        bool running = elapsed >= 0 && elapsed < total;
        int seconds = running ? (int)Math.Ceiling(total - elapsed) : elapsed < 0 ? (int)Math.Ceiling(total) : 0;
        bool last = running && seconds <= 3;
        var colour = last ? Amber : Accent;
        double into = running ? elapsed - Math.Floor(elapsed) : 1;
        double pulse = running ? 1 + (last ? 0.12 : 0.07) * Math.Pow(1 - Math.Min(1, into / 0.35), 2) : 1;
        double thick = r * (last ? 0.105 : 0.08);

        dc.PushOpacity(appear);
        dc.PushTransform(new ScaleTransform(pulse * (0.9 + 0.1 * appear), pulse * (0.9 + 0.1 * appear), centre.X, centre.Y));
        var glow = new RadialGradientBrush(Color.FromArgb(0x40, colour.R, colour.G, colour.B), Color.FromArgb(0, colour.R, colour.G, colour.B));
        dc.DrawEllipse(glow, null, centre, r * 1.55, r * 1.55);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xE0, 0x0F, 0x17, 0x2A)), new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), thick), centre, r, r);
        if (left > 0.001)
        {
            var pen = new Pen(new SolidColorBrush(colour), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (left >= 0.999) dc.DrawEllipse(null, pen, centre, r, r);
            else
            {
                // From twelve o'clock, clockwise, as much of the ring as there is time left.
                double angle = 2 * Math.PI * left;
                var start = new Point(centre.X, centre.Y - r);
                var end = new Point(centre.X + r * Math.Sin(angle), centre.Y - r * Math.Cos(angle));
                var arc = new StreamGeometry();
                using (var g = arc.Open())
                {
                    g.BeginFigure(start, false, false);
                    g.ArcTo(end, new Size(r, r), 0, angle > Math.PI, SweepDirection.Clockwise, true, true);
                }
                dc.DrawGeometry(null, pen, arc);
            }
        }
        string middle = elapsed < 0 ? "?" : running ? seconds.ToString(CultureInfo.InvariantCulture) : "0";
        var number = Text(middle, r * 0.9, new SolidColorBrush(Colors.White), Bold, r * 2, 1);
        dc.DrawText(number, new Point(centre.X - number.Width / 2, centre.Y - number.Height / 2));
        dc.Pop();
        string words = label is { Length: > 0 } own ? own : elapsed < 0 ? "Get ready to think" : running ? "Think it through" : "Answer next";
        var caption = Text(words, labelSize, new SolidColorBrush(running ? colour : Color.FromRgb(0xCB, 0xD5, 0xE1)), SemiBold, labelWidth, 2);
        caption.TextAlignment = TextAlignment.Center;
        double x = Math.Min(centre.X - labelWidth / 2, SafeRight - 30 * U - labelWidth);
        var y = centre.Y + r * 1.22;
        if (labelSize < 28 * U)
        {
            // A small ring in a corner: its words on a dark band so they read over any screen.
            var band = new Rect(x + (labelWidth - caption.Width) / 2 - 14 * U, y - 4 * U, caption.Width + 28 * U, caption.Height + 8 * U);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD0, 0x0B, 0x11, 0x1C)), null, band, 10 * U, 10 * U);
        }
        dc.DrawText(caption, new Point(x, y));
        dc.Pop();
    }

    // ------------------------------------------------------------------ key terms

    /// <summary>
    /// A key term the first time it is said: a small label at the top left (the term, and what it means), sliding in
    /// for a moment, clear of the captions below and of the screen's middle.
    /// </summary>
    private void DrawTerms(DrawingContext dc, double time, int scene)
    {
        // Below the chapter sign when one is showing (the same room the content leaves for it), else near the top.
        bool signpost = C.Canvas.Signpost && !OpeningOrClosing(scene) && _timeline.ChapterAt(time) is not null;
        double y = TopMargin(signpost ? 90 * U : 36 * U) + (C.Scenes[scene].Label is { Length: > 0 } ? 70 * U : 0);
        foreach (var (term, since) in _timeline.TermsAt(time))
        {
            double a = Math.Clamp(since / 0.25, 0, 1) * Math.Clamp((KeyTerms.ShowSeconds - since) / 0.35, 0, 1);
            if (a <= 0) continue;
            var name = Text(term.Term, 30 * U, Brushes.White, Bold, 560 * U, 1);
            var meaning = Text(term.Meaning, 23 * U, new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)), Regular, 560 * U, 2);
            double pad = 16 * U, bar = 6 * U;
            var box = new Rect(40 * U - (1 - VideoPlan.Ease(Math.Clamp(since / 0.35, 0, 1))) * 24 * U, y,
                bar + pad * 2 + Math.Max(name.Width, meaning.Width), pad * 1.6 + name.Height + meaning.Height);
            dc.PushOpacity(a);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C)), null, box, 12 * U, 12 * U);
            dc.DrawRoundedRectangle(new SolidColorBrush(Accent), null, new Rect(box.X, box.Y, bar, box.Height), 3 * U, 3 * U);
            dc.DrawText(name, new Point(box.X + bar + pad, box.Y + pad * 0.7));
            dc.DrawText(meaning, new Point(box.X + bar + pad, box.Y + pad * 0.7 + name.Height + 2 * U));
            dc.Pop();
            y += box.Height + 12 * U;
        }
    }
}

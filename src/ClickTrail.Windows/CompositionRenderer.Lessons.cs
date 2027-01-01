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
        var area = LessonAreaAt(index, local);
        double titleBar = 44 * U, corner = 8 * U, pad = 22 * U;
        var panel = area;
        DrawWindowShadow(dc, panel, corner, still: area == LessonArea(index));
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
        var title = Text(s.Title is { Length: > 0 } n ? TitleWords(n) : "Terminal", 20 * U, new SolidColorBrush(chrome), Regular, panel.Width * 0.6, 1);
        Put(dc, title, new Point(sign.Right + 12 * U, panel.Y + (titleBar - title.Height) / 2));
        var glyph = new Pen(new SolidColorBrush(chrome), 1.4 * U);
        double bw = 46 * U, cy = panel.Y + titleBar / 2, bx = panel.Right - bw * 3 + bw / 2;
        dc.DrawLine(glyph, new Point(bx - 6 * U, cy), new Point(bx + 6 * U, cy));
        bx += bw;
        dc.DrawRectangle(null, glyph, new Rect(bx - 6 * U, cy - 6 * U, 12 * U, 12 * U));
        bx += bw;
        dc.DrawLine(glyph, new Point(bx - 6 * U, cy - 6 * U), new Point(bx + 6 * U, cy + 6 * U));
        dc.DrawLine(glyph, new Point(bx - 6 * U, cy + 6 * U), new Point(bx + 6 * U, cy - 6 * U));

        // Text large enough to read on a phone: lines wrap at the window's edge rather than shrink.
        int longest = plan.Rows.Where(r => !r.Folded).Select(r => r.Prompt.Length + r.Text.Length).DefaultIfEmpty(40).Max();
        double size = 30 * U;
        int Columns(double at) => Math.Max(20, (int)((screen.Width - 2 * pad) / CharWidth(at)));
        while (size > 24 * U && Columns(size) < Math.Min(longest, 90)) size -= 1 * U;
        int cols = Columns(size);
        double charW = CharWidth(size), lineH = size * 1.45;
        int rows = Math.Max(3, (int)((screen.Height - 2 * pad) / lineH));

        // Each line as it shows now: a command line grows as it is typed (and wraps as it grows). High: how much of its
        // height it has, while lines fold away or come back; From: where its part begins in the line.
        var visual = new List<(int Row, string Prompt, string Text, double Arrive, double High, double Seen, int From)>();
        int caretRow = -1;
        for (int ri = 0; ri < plan.Rows.Count; ri++)
        {
            var row = plan.Rows[ri];
            if (local < row.Appear && !_poster) break;
            var (high, seen) = row.Here(_poster ? double.PositiveInfinity : local);
            if (high <= 0.001) continue;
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
                visual.Add((ri, prompt, text, arrive, high, seen, Math.Max(0, from - row.Prompt.Length)));
            }
        }
        // How far down each line stands, in lines: one that folds away takes less and less.
        var down = new double[visual.Count + 1];
        for (int v = 0; v < visual.Count; v++) down[v + 1] = down[v] + visual[v].High;
        var filter = plan.FilterAt(_poster ? double.PositiveInfinity : local);
        double bar = filter is null ? 0 : lineH * 1.5 * filter.Bar;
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
        double arrived = _poster ? down[^1] : visual.Sum(v => v.High * VideoPlan.Ease(Math.Clamp((local - v.Arrive) / 0.12, 0, 1)));
        double fit = Math.Max(2, rows - bar / lineH), offset = Math.Max(0, arrived - fit);
        if (mine.Count > 0)
        {
            double lowest = Math.Max(0, down[mine[^1] + 1] + 1 - fit), highest = Math.Max(0, down[mine[0]] - 1);
            double want = lowest > highest ? highest : Math.Clamp(offset, lowest, highest);
            offset += (want - offset) * VideoPlan.Ease(focusShown);
        }
        double top = screen.Y + pad + bar;
        double Y(int v) => top + (down[v] - offset) * lineH;
        Rect? focusBox = null;
        if (mine.Count > 0)
        {
            double widest = mine.Max(i => (visual[i].Prompt.Length + visual[i].Text.Length) * charW);
            focusBox = new Rect(screen.X + pad - 10 * U, Y(mine[0]) - size * 0.15, Math.Min(screen.Width - pad, widest + 20 * U), (down[mine[^1] + 1] - down[mine[0]]) * lineH);
        }

        dc.PushClip(new RectangleGeometry(screen));
        if (bar > 0) dc.PushClip(new RectangleGeometry(new Rect(screen.X, screen.Y + bar, screen.Width, screen.Height - bar)));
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
        int newest = 0;
        while (newest < visual.Count && down[newest] < Math.Floor(offset) - (zoomed ? rows : 1)) newest++;
        for (int v = newest; v < visual.Count; v++)
        {
            double y = Y(v);
            if (y > screen.Bottom) break;
            var (row, prompt, text, _, _, seen, from) = visual[v];
            double x = screen.X + pad;
            if (seen <= 0.01) continue;
            if (seen < 1) dc.PushOpacity(seen);
            if (plan.Rows[row].Stands > 0)
            {
                DrawFoldLine(dc, text, new Point(x, y), size, light);
                if (seen < 1) dc.Pop();
                continue;
            }
            if (filter is { Lit: > 0 } && row >= filter.Filter.From && row <= filter.Filter.To) DrawFound(dc, filter.Filter, plan.Rows[row].Text, from, text.Length, new Point(x, y), size, charW, filter.Lit, light);
            if (prompt.Length > 0)
                x = DrawLaid(dc, Laid((prompt, size, false, promptTag), () => [(TerminalText(prompt, size, promptInk), 0)]), new Point(x, y));
            if (text.Length > 0)
                x = DrawLaid(dc, Laid((text, size, false, textTag), () => [(TerminalText(text, size, ink), 0)]), new Point(x, y));
            // The caret blinks where the next letter goes.
            if (v == visual.Count - 1 && caretRow == visual[v].Row && ((int)(local * 2.5) % 2 == 0 || _poster))
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xC0, ink.R, ink.G, ink.B)), null, new Rect(x + 1 * U, y + size * 0.1, charW * 0.9, size * 1.15));
            if (seen < 1) dc.Pop();
        }
        if (zoomed) dc.Pop();
        if (bar > 0)
        {
            dc.Pop();
            DrawFilterBar(dc, new Rect(screen.X, screen.Y + bar - lineH * 1.5, screen.Width, lineH * 1.5), filter!, local, size, charW, light);
        }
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
        var tint = light ? Color.FromArgb((byte)(0xC0 * shown), 0xFF, 0xF1, 0xB8) : Color.FromArgb((byte)(MarkTintAlpha * shown), Amber.R, Amber.G, Amber.B);
        var edge = light ? Color.FromArgb((byte)(255 * shown), 0xB4, 0x83, 0x09) : Color.FromArgb((byte)(255 * shown), Amber.R, Amber.G, Amber.B);
        dc.DrawRoundedRectangle(new SolidColorBrush(tint), new Pen(new SolidColorBrush(edge), 2 * U), box, 6 * U, 6 * U);
        dc.DrawRoundedRectangle(new SolidColorBrush(edge), null, new Rect(box.X, box.Y, 6 * U, box.Height), 3 * U, 3 * U);
    }

    // ------------------------------------------------------------------ memory

    private readonly Dictionary<Scene, (IReadOnlyList<MemoryState> States, IReadOnlyList<string> Places, MemoryNeeds Needs)> _memory = new();
    private readonly Dictionary<Scene, MemoryLayout> _memoryLayouts = new();

    /// <summary>
    /// How much room a memory scene's parts need at the starting size (text 25 high, rows 48), from the most each ever
    /// holds: the code, the stack, one heap object, and the heap's columns and rows.
    /// </summary>
    /// <param name="HeapRows">The rows each band of heap places needs: as many as its tallest object ever has.</param>
    private sealed record MemoryNeeds(double CodeW, double CodeH, double StackW, double ObjectW, double Block, double Between, int HeapCols, IReadOnlyList<int> HeapRows, double NoteRoom)
    {
        /// <summary>The most static fields any step shows (0: none, and no room kept for them).</summary>
        public int StaticRows { get; init; }
        public double HeapW => HeapCols * ObjectW + (HeapCols - 1) * Apart;
        public double Apart { get; init; }
    }

    /// <summary>
    /// Where a memory scene's parts go and how large they are (<see cref="K"/> times the starting size): worked out
    /// once for the scene, so nothing moves from step to step.
    /// </summary>
    /// <param name="BandTops">Where each band of heap places starts, below the heap's top.</param>
    /// <param name="BandHeights">Each band's height, with the room to the next.</param>
    private sealed record MemoryLayout(double K, Rect? Code, Rect Stack, Rect Heap, double Top, int HeapCols, double SlotW,
        IReadOnlyList<double> BandTops, IReadOnlyList<double> BandHeights, double NoteRoom)
    {
        /// <summary>All of it: the code, the stack and the heap with their headings, and the room for a step's note under them.</summary>
        public Rect Bounds
        {
            get
            {
                var all = new Rect(Stack.X, Top, Heap.Right - Stack.X, Stack.Bottom - Top + NoteRoom);
                if (Code is { } c) all.Union(c);
                return all;
            }
        }
    }

    private (IReadOnlyList<MemoryState> States, IReadOnlyList<string> Places, MemoryNeeds Needs) MemoryOf(Scene s)
    {
        if (_memory.TryGetValue(s, out var known)) return known;
        var all = MemoryState.Of(s);
        var places = MemoryState.Places(all);
        return _memory[s] = (all, places, MeasureMemory(s, all, places));
    }

    private MemoryNeeds MeasureMemory(Scene s, IReadOnlyList<MemoryState> states, IReadOnlyList<string> places)
    {
        double rowH = 48 * U, font = 25 * U, gap = 14 * U, apart = 24 * U;
        double Wide(string? text, double size, Typeface face) =>
            string.IsNullOrEmpty(text) ? 0 : Text(text, size, Brushes.White, face, 100000, 1).WidthIncludingTrailingWhitespace;
        // A row: its type and name on the left, its value in a box on the right (46% of the row, up to 220).
        double Row(MemoryCell c)
        {
            double label = 14 * U + (c.Type is { Length: > 0 } t ? Wide(t, font * 0.85, Code) + 8 * U : 0) + Wide(c.Name, font, Code) + 6 * U;
            double value = c.IsNull ? 46 * U + Wide("null", font * 0.85, Code) : c.IsReference ? 60 * U : Wide(c.Value, font, Code) + 28 * U;
            // A little spare: text drawn larger is not quite that much wider in pixels, and a name is cut rather than overflow.
            return Math.Max((label * 1.08 + 16 * U) / 0.54, Math.Min(value, 220 * U) * 1.08 / 0.46);
        }
        double stackW = 300 * U, objectW = 260 * U;
        foreach (var state in states)
        {
            foreach (var frame in state.Stack)
            {
                stackW = Math.Max(stackW, 14 * U + Wide(frame.Name, font, Bold) + 24 * U);
                foreach (var cell in frame.Variables) stackW = Math.Max(stackW, Row(cell));
            }
            foreach (var cell in state.Statics) stackW = Math.Max(stackW, Row(cell));
            foreach (var o in state.Heap)
            {
                objectW = Math.Max(objectW, 14 * U + Wide(o.Type, font, Bold) + 24 * U + (s.FadeUnused ? Wide(UnusedWord, font * 0.85, SemiBold) + 14 * U : 0));
                if (o.Value is { } value) objectW = Math.Max(objectW, Wide(value, font, Code) + 50 * U);
                foreach (var cell in o.Fields) objectW = Math.Max(objectW, Row(cell));
            }
        }
        int heapCols = places.Count > 4 ? 2 : 1;
        // Each place as tall as the objects it ever holds, and each band of places as tall as its tallest: a long
        // array does not make every place as tall as itself.
        var rowsOf = places.Select(id => states.SelectMany(x => x.Heap).Where(o => o.Id == id)
            .Select(o => Math.Max(1, o.Fields.Count + (o.Value is null ? 0 : 1)) + 1).DefaultIfEmpty(2).Max()).ToList();
        var bands = new List<int>();
        for (int p = 0; p < rowsOf.Count; p += heapCols) bands.Add(rowsOf.Skip(p).Take(heapCols).Max());
        if (bands.Count == 0) bands.Add(2);
        // Static fields go at the top of the stack's column, in a box of their own with the stack's label under it.
        int staticRows = states.Max(x => x.Statics.Count);
        double staticRoom = staticRows > 0 ? rowH * (staticRows + 1) + gap + 44 * U : 0;
        double tallest = staticRoom + Math.Max(rowH, states.Max(x => x.Stack.Sum(f => rowH * (f.Variables.Count + 1) + gap)) - gap);
        double block = Math.Max(tallest, bands.Sum(r => r * rowH + apart) - apart);
        // Room between the stack and the heap for the arrows to bend in, when there are any.
        bool arrows = states.Any(x => Cells(x).Any(c => c.Cell.IsReference && !c.Cell.IsNull));
        double codeW = 0, codeH = 0;
        if (s.Code is { Length: > 0 })
        {
            var lines = CompositionTimeline.CodeLines(s);
            int longest = Math.Max(20, lines.Max(l => l.Length) + 4);
            codeW = longest * 0.6 * font + 1.6 * font;
            codeH = lines.Length * 1.5 * font + 2 * font;
        }
        double noteRoom = s.Steps.Any(x => x.Note is { Length: > 0 }) ? 90 * U : 0;
        return new MemoryNeeds(codeW, codeH, stackW, objectW, block, arrows ? 100 * U : 50 * U, heapCols, bands, noteRoom) { Apart = 30 * U, StaticRows = staticRows };
    }

    /// <summary>
    /// A memory scene laid out in <paramref name="area"/>: everything measured at one size, then grown or shrunk
    /// together to fill the room, as a code window's text is (up to 1.8 times, about the size code scenes reach). The
    /// code goes beside the diagram, as most teaching tools show it, or above it when that lets everything be clearly
    /// larger.
    /// </summary>
    private MemoryLayout LayOutMemory(MemoryNeeds n, Rect area)
    {
        double head = 44 * U, apart = 24 * U;
        double diagramW = n.StackW + n.Between + n.HeapW, diagramH = head + n.Block;
        double room = Math.Max(1, area.Height - n.NoteRoom);
        double Scale(double w, double h) => Math.Clamp(Math.Min(area.Width / w, room / h), 0.2, 1.8);
        bool code = n.CodeW > 0;
        double beside = code ? Scale(n.CodeW + 40 * U + diagramW, Math.Max(n.CodeH, diagramH)) : Scale(diagramW, diagramH);
        double above = code ? Scale(Math.Max(n.CodeW, diagramW), n.CodeH + 36 * U + diagramH) : 0;
        bool stacked = above > beside * 1.1;
        double k = stacked ? above : beside;
        Rect? codeBox = null;
        double x0, top;
        if (!code)
        {
            x0 = area.X + (area.Width - k * diagramW) / 2;
            top = area.Y + Math.Max(0, (room - k * diagramH) / 2);
        }
        else if (!stacked)
        {
            double w = k * (n.CodeW + 40 * U + diagramW), h = k * Math.Max(n.CodeH, diagramH);
            double left = area.X + (area.Width - w) / 2, y0 = area.Y + Math.Max(0, (room - h) / 2);
            codeBox = new Rect(left, y0 + (h - k * n.CodeH) / 2, k * n.CodeW, k * n.CodeH);
            x0 = left + k * (n.CodeW + 40 * U);
            top = y0 + (h - k * diagramH) / 2;
        }
        else
        {
            double h = k * (n.CodeH + 36 * U + diagramH), y0 = area.Y + Math.Max(0, (room - h) / 2);
            codeBox = new Rect(area.X + (area.Width - k * n.CodeW) / 2, y0, k * n.CodeW, k * n.CodeH);
            x0 = area.X + (area.Width - k * diagramW) / 2;
            top = y0 + k * (n.CodeH + 36 * U);
        }
        var stack = new Rect(x0, top + k * head, k * n.StackW, k * n.Block);
        var heap = new Rect(stack.Right + k * n.Between, stack.Y, k * n.HeapW, k * n.Block);
        var heights = n.HeapRows.Select(r => k * (r * 48 * U + apart)).ToList();
        var tops = new List<double>();
        double down = 0;
        foreach (double h in heights) { tops.Add(down); down += h; }
        return new MemoryLayout(k, codeBox, stack, heap, top, n.HeapCols, k * n.ObjectW, tops, heights, n.NoteRoom);
    }

    /// <summary>
    /// The stack and the heap as a line of code leaves them: frames with their variables on the left (the newest on
    /// top), objects on the right in places they keep, arrows from references to the objects they point at, a crossed
    /// box for null. What changed in a step flashes with an outline; new objects pop in; objects let go fade out.
    /// With code, the code is beside the diagram (or above it) with the line just run marked.
    /// </summary>
    private void DrawMemory(DrawingContext dc, int index, Scene s, double local)
    {
        if (_timeline.Lesson(index) is not { } plan || s.Steps.Count == 0) return;
        var (states, places, needs) = MemoryOf(s);
        int k = _poster ? states.Count - 1 : plan.StepAt(local);
        double since = _poster ? 10 : local - plan.Steps[k];
        var state = states[k];
        var before = k > 0 ? states[k - 1] : null;
        var whole = LessonArea(index);
        if (!_memoryLayouts.TryGetValue(s, out var lay)) _memoryLayouts[s] = lay = LayOutMemory(needs, whole);
        var note = s.Steps[k].Note;
        double z = lay.K, rowH = 48 * U * z, font = 25 * U * z, gap = 14 * U * z, head = 44 * U * z;
        Rect? codePanel = lay.Code is { } codeBox ? DrawCodeBeside(dc, s, codeBox, s.Steps[k].CodeLine, since, 25 * U * z) : null;
        var label = new SolidColorBrush(IsLight(Paper) ? Color.FromRgb(0x47, 0x55, 0x69) : Color.FromRgb(0x94, 0xA3, 0xB8));
        var stackBox = lay.Stack;
        var heapBox = lay.Heap;
        double groupTop = lay.Top, slotW = lay.SlotW;
        int heapCols = lay.HeapCols;
        void Heading(string word, Rect box, double at)
        {
            var t = Text(word, 22 * U * z, label, Bold, box.Width, 1);
            Put(dc, t, new Point(box.X, at + (head - t.Height) / 2 - 4 * U * z));
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0x94, 0xA3, 0xB8)), 1.5 * U * z), new Point(box.X, at + head - 8 * U * z), new Point(box.Right, at + head - 8 * U * z));
        }
        Heading(needs.StaticRows > 0 ? "STATIC" : "STACK", stackBox, groupTop);
        Heading("HEAP", heapBox, groupTop);

        // Where each cell's value sits (for arrows), by frame and name or object and field, and the frame or object
        // it is in (an arrow leaves by that box's side).
        var cellAt = new Dictionary<string, Rect>(StringComparer.Ordinal);
        var holders = new Dictionary<string, Rect>(StringComparer.Ordinal);
        var objectAt = new Dictionary<string, Rect>(StringComparer.Ordinal);
        bool Changed(string key, string shown, IEnumerable<(string Key, string Shown)> old) =>
            before is not null && !old.Any(o => o.Key == key && o.Shown == shown);
        var oldCells = before is null ? new List<(string, string)>()
            : Cells(before).Select(x => (x.Key, x.Cell.Shown)).Concat(before.Heap.Select(o => ("h:" + o.Id + ".=", o.Value ?? ""))).ToList();
        double flash = before is null ? 0 : Math.Clamp(1 - (since - 1.2) / 0.6, 0, 1);

        // Static fields first, in a box of their own at the top of the column: they belong to the type, not to a
        // method, and outlive every frame. The stack's label comes under them.
        double y = stackBox.Y;
        if (needs.StaticRows > 0)
        {
            if (state.Statics.Count > 0)
            {
                var box = new Rect(stackBox.X, y, stackBox.Width, rowH * (state.Statics.Count + 1));
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0F, 0x17, 0x2A)),
                    new Pen(new SolidColorBrush(Color.FromArgb(0xA0, StaticInk.R, StaticInk.G, StaticInk.B)), 1.5 * U * z) { DashStyle = DashStyles.Dash }, box, 8 * U * z, 8 * U * z);
                var name = Text("static fields", font, new SolidColorBrush(StaticInk), Bold, box.Width - 24 * U * z, 1);
                Put(dc, name, new Point(box.X + 14 * U * z, box.Y + (rowH - name.Height) / 2));
                var keys = Named(state.Statics.ToList(), StaticPrefix).ToList();
                for (int v = 0; v < state.Statics.Count; v++)
                {
                    var row = new Rect(box.X, box.Y + rowH * (v + 1), box.Width, rowH);
                    string key = keys[v].Key;
                    DrawCell(dc, state.Statics[v], row, font, Changed(key, state.Statics[v].Shown, oldCells) ? flash : 0, cellAt, key, z);
                    holders[key] = box;
                }
            }
            y += rowH * (needs.StaticRows + 1) + gap;
            Heading("STACK", stackBox, y);
            y += head;
        }
        // The stack, from the top down, as teaching diagrams draw it: the first frame at the top, each called one
        // below it. A frame given a new variable grows downward, so nothing above it moves.
        for (int fi = 0; fi < state.Stack.Count; fi++)
        {
            var frame = state.Stack[fi];
            var keys = Named(frame.Variables, FramePrefix(fi, frame)).ToList();
            double h = rowH * (frame.Variables.Count + 1);
            var box = new Rect(stackBox.X, y, stackBox.Width, h);
            y += h;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0F, 0x17, 0x2A)), new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0x94, 0xA3, 0xB8)), 1.5 * U * z), box, 8 * U * z, 8 * U * z);
            var name = Text(frame.Name, font, new SolidColorBrush(Accent), Bold, box.Width - 24 * U * z, 1);
            Put(dc, name, new Point(box.X + 14 * U * z, box.Y + (rowH - name.Height) / 2));
            for (int v = 0; v < frame.Variables.Count; v++)
            {
                var cell = frame.Variables[v];
                var row = new Rect(box.X, box.Y + rowH * (v + 1), box.Width, rowH);
                string key = keys[v].Key;
                DrawCell(dc, cell, row, font, Changed(key, cell.Shown, oldCells) ? flash : 0, cellAt, key, z);
                holders[key] = box;
            }
            y += gap;
        }

        // The heap: each object in its own place, kept from step to step.
        var order = places.ToList();
        Rect Slot(string id)
        {
            int p = order.IndexOf(id);
            int band = Math.Clamp(p / heapCols, 0, lay.BandTops.Count - 1);
            return new Rect(heapBox.X + p % heapCols * (slotW + 30 * U * z), heapBox.Y + lay.BandTops[band], slotW, lay.BandHeights[band] - 24 * U * z);
        }
        var shownObjects = state.Heap.Select(o => (o, Fading: false)).ToList();
        // An object that goes because nothing uses it is marked for a moment first.
        double marked = s.FadeUnused ? MemoryLife.Marked(plan.Steps, k) : 0;
        if (before is not null && since < marked + 0.6)
            shownObjects.AddRange(before.Heap.Where(o => state.Heap.All(n => n.Id != o.Id)).Select(o => (o, Fading: true)));
        foreach (var (o, fading) in shownObjects)
        {
            bool fresh = before is not null && before.Heap.All(x => x.Id != o.Id);
            double appear = fading ? 1 - Math.Clamp((since - marked) / 0.6, 0, 1) : fresh ? VideoPlan.Ease(Math.Clamp(since / 0.35, 0, 1)) : 1;
            if (appear <= 0) continue;
            var slot = Slot(o.Id);
            int lines = Math.Max(1, o.Fields.Count + (o.Value is null ? 0 : 1));
            var box = new Rect(slot.X, slot.Y, slot.Width, rowH * (lines + 1));
            objectAt[o.Id] = box;
            double grow = fresh ? 0.85 + 0.15 * appear : 1;
            dc.PushOpacity(appear);
            dc.PushTransform(new ScaleTransform(grow, grow, box.X + box.Width / 2, box.Y + box.Height / 2));
            var edge = fading ? new Pen(new SolidColorBrush(Color.FromArgb(0xA0, 0x94, 0xA3, 0xB8)), 1.5 * U * z) { DashStyle = DashStyles.Dash }
                : new Pen(new SolidColorBrush(Color.FromArgb(0x90, Added.R, Added.G, Added.B)), 1.8 * U * z);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0F, 0x17, 0x2A)), edge, box, 8 * U * z, 8 * U * z);
            var type = Text(o.Type, font, new SolidColorBrush(Color.FromRgb(0x93, 0xC5, 0xFD)), Bold, box.Width - 24 * U * z, 1);
            Put(dc, type, new Point(box.X + 14 * U * z, box.Y + (rowH - type.Height) / 2));
            if (fading && marked > 0) DrawUnused(dc, box, rowH, font);
            int r = 1;
            if (o.Value is { } value)
            {
                var row = new Rect(box.X, box.Y + rowH, box.Width, rowH);
                string key = "h:" + o.Id + ".=";
                DrawCell(dc, new MemoryCell { Name = "", Value = value }, row, font, !fading && Changed(key, value, oldCells) && !fresh ? flash : 0, null, key, z);
                r++;
            }
            foreach (var (cell, key) in Named(o.Fields, "h:" + o.Id + "."))
            {
                var row = new Rect(box.X, box.Y + rowH * r++, box.Width, rowH);
                DrawCell(dc, cell, row, font, !fading && Changed(key, cell.Shown, oldCells) && !fresh ? flash : 0, fading && marked <= 0 ? null : cellAt, key, z);
                if (!fading) holders[key] = box;
            }
            dc.Pop();
            dc.Pop();
        }

        // Arrows from each reference to its object, drawn over the boxes; a new or moved one grows in. Each leaves its
        // frame or object by the side that faces the object, level with its own row, so it runs over no other value on
        // the way, and goes into the object's side as nearly level as the object allows.
        foreach (var (key, cell) in Cells(state))
        {
            if (!cell.IsReference || cell.IsNull || !cellAt.TryGetValue(key, out var from) || !objectAt.TryGetValue(cell.Ref!, out var to)) continue;
            bool moved = before is not null && Changed(key, cell.Shown, oldCells);
            double grow = moved ? VideoPlan.Ease(Math.Clamp(since / 0.45, 0, 1)) : 1;
            var holder = holders.TryGetValue(key, out var held) ? held : from;
            var (dot, exit, c1, c2, end) = ReferenceRoute(from, holder, to, rowH, 50 * U * z);
            DrawReference(dc, dot, exit, c1, c2, end, grow, moved && flash > 0, z);
        }
        if (marked > 0) DrawArrowsOfUnused(dc, shownObjects.Where(x => x.Fading).Select(x => x.o), cellAt, objectAt, 1 - Math.Clamp((since - marked) / 0.6, 0, 1), rowH, z);

        if (note is { Length: > 0 } words)
        {
            double a = _poster ? 1 : Math.Clamp(since / 0.3, 0, 1);
            double nz = Math.Clamp(z, 1, 1.25);
            // Under the diagram and the code, across the middle, wherever they end.
            var t = Text(words, 26 * U * nz, Brushes.White, SemiBold, whole.Width - 60 * U, 2);
            double under = Math.Max(stackBox.Bottom, codePanel?.Bottom ?? 0) + 28 * U;
            var box = new Rect(whole.X + (whole.Width - t.Width) / 2 - 22 * U * nz, Math.Min(under, whole.Bottom - t.Height - 18 * U * nz), t.Width + 44 * U * nz, t.Height + 18 * U * nz);
            dc.PushOpacity(a);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD0, 0x0B, 0x11, 0x1C)), null, box, box.Height / 2, box.Height / 2);
            Put(dc, t, new Point(box.X + 22 * U * nz, box.Y + 9 * U * nz));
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
        foreach (var (cell, key) in Named(state.Statics.ToList(), StaticPrefix))
            yield return (key, cell);
        for (int f = 0; f < state.Stack.Count; f++)
            foreach (var (cell, key) in Named(state.Stack[f].Variables, FramePrefix(f, state.Stack[f])))
                yield return (key, cell);
        foreach (var o in state.Heap)
            foreach (var (cell, key) in Named(o.Fields, "h:" + o.Id + "."))
                yield return (key, cell);
    }

    private const string StaticPrefix = "st:";

    /// <summary>Static fields' own colour (teal), apart from the accent the frames' names take and the amber of a mark.</summary>
    private static readonly Color StaticInk = Color.FromRgb(0x5E, 0xEA, 0xD4);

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
    private void DrawCell(DrawingContext dc, MemoryCell cell, Rect row, double font, double flash, Dictionary<string, Rect>? places, string key, double z)
    {
        // Every gap and line grows with the diagram (z times the starting size), as the text does.
        double U = this.U * z;
        // Never a box of no size, however small the rows get.
        double valueW = Math.Max(1, Math.Min(row.Width * 0.46, 220 * U)), inset = Math.Min(6 * U, row.Height / 4);
        var valueBox = new Rect(row.Right - valueW - 10 * U, row.Y + inset, valueW, Math.Max(1, row.Height - 2 * inset));
        if (cell.Name.Length > 0 || cell.Type is { Length: > 0 })
        {
            var grey = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
            double x = row.X + 14 * U;
            if (cell.Type is { Length: > 0 } type)
            {
                // The type takes the room the name leaves (at least 30% of the row): a long type beside a short name
                // ("List<string> all") is shown whole.
                double nameW = cell.Name.Length > 0 ? Text(cell.Name, font, Brushes.White, Code, 100000, 1).WidthIncludingTrailingWhitespace : 0;
                var t = Text(type, font * 0.85, grey, Code, Math.Max(row.Width * 0.3, valueBox.X - x - 6 * U - nameW - 8 * U), 1);
                Put(dc, t, new Point(x, row.Y + (row.Height - t.Height) / 2));
                x += t.Width + 8 * U;
            }
            var n = Text(cell.Name, font, Brushes.White, Code, Math.Max(10, valueBox.X - x - 6 * U), 1);
            Put(dc, n, new Point(x, row.Y + (row.Height - n.Height) / 2));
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
            Put(dc, t, new Point(cross.Right + 8 * U, mid.Y - t.Height / 2));
        }
        else if (cell.IsReference)
        {
            dc.DrawEllipse(new SolidColorBrush(Added), new Pen(Brushes.White, 1.2 * U), mid, 7 * U, 7 * U);
            if (places is not null) places[key] = valueBox;
        }
        else
        {
            var t = Text(cell.Value ?? "", font, new SolidColorBrush(Color.FromRgb(0xF2, 0xCC, 0x60)), Code, valueBox.Width - 12 * U, 1);
            Put(dc, t, new Point(mid.X - t.Width / 2, mid.Y - t.Height / 2));
        }
        if (flash > 0)
        {
            // What changed: a thick outline that fades, so the change is seen by its shape, not its colour alone.
            var glow = valueBox;
            glow.Inflate(3 * U, 3 * U);
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(255 * flash), Amber.R, Amber.G, Amber.B)), 3.5 * U), glow, 7 * U, 7 * U);
        }
    }

    /// <summary>
    /// The way a reference's arrow goes, from the dot in its value box (<paramref name="from"/>, in the frame or object
    /// <paramref name="holder"/>) to the object <paramref name="to"/>: straight to the holder's side, level with its
    /// row, then a curve (through the two middle points) into the object's side, as nearly level as the object allows.
    /// To the right it bends only in the gap between them, so it runs over no other value on the way.
    /// </summary>
    internal static (Point Dot, Point Exit, Point C1, Point C2, Point End) ReferenceRoute(Rect from, Rect holder, Rect to, double rowH, double reach)
    {
        var dot = new Point(from.X + from.Width / 2, from.Y + from.Height / 2);
        double top = to.Y + rowH / 2, level = Math.Clamp(dot.Y, top, Math.Max(top, to.Bottom - rowH / 2));
        if (to.X >= holder.Right - 1)
        {
            // To the right (the stack to the heap, one heap column to the next): across the gap between them.
            var exit = new Point(holder.Right, dot.Y);
            var end = new Point(to.X, level);
            double d = Math.Max(reach * 0.8, (end.X - exit.X) * 0.5);
            return (dot, exit, exit + new Vector(d, 0), end - new Vector(d, 0), end);
        }
        if (to.Right > holder.X + 1)
        {
            // Above or below in the same column (one object to another, or itself): out by the right side and back
            // in round it.
            var exit = new Point(holder.Right, dot.Y);
            var end = new Point(to.Right, level);
            double d = reach + Math.Abs(end.Y - exit.Y) * 0.15;
            return (dot, exit, exit + new Vector(d, 0), end + new Vector(d, 0), end);
        }
        {
            // To the left: from the dot into the object's right side.
            var end = new Point(to.Right, level);
            double d = Math.Max(reach * 0.8, (dot.X - end.X) * 0.45);
            return (dot, dot, dot - new Vector(d, 0), end + new Vector(d, 0), end);
        }
    }

    /// <summary>
    /// A reference's arrow: straight from the dot to where it leaves its frame or object, then a curve (through
    /// <paramref name="c1"/> and <paramref name="c2"/>) into the object it names, with a head. A new one grows along
    /// its way, by length, so it moves at one speed.
    /// </summary>
    private void DrawReference(DrawingContext dc, Point dot, Point exit, Point c1, Point c2, Point end, double grow, bool bright, double z)
    {
        if (grow <= 0) return;
        var points = new List<Point>(27) { dot };
        if ((exit - dot).Length > 0.5) points.Add(exit);
        for (int i = 1; i <= 24; i++)
        {
            double t = i / 24.0, u = 1 - t;
            points.Add(new Point(u * u * u * exit.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * end.X,
                u * u * u * exit.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * end.Y));
        }
        double left = 0;
        for (int i = 1; i < points.Count; i++) left += (points[i] - points[i - 1]).Length;
        left *= Math.Min(1, grow);
        var path = new StreamGeometry();
        var tip = dot;
        var dir = new Vector(0, 0);
        using (var g = path.Open())
        {
            g.BeginFigure(dot, false, false);
            for (int i = 1; i < points.Count && left > 0; i++)
            {
                var step = points[i] - points[i - 1];
                double length = step.Length;
                if (length < 1e-6) continue;
                dir = step;
                tip = length <= left ? points[i] : points[i - 1] + step * (left / length);
                left -= length;
                g.LineTo(tip, true, true);
            }
        }
        // Lines no thinner than reads, however small the diagram.
        double w = U * Math.Max(0.6, z);
        var colour = bright ? Amber : Color.FromRgb(0x93, 0xC5, 0xFD);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(colour), 2.6 * w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, path);
        if (dir.Length < 0.001) return;
        dir.Normalize();
        var side = new Vector(-dir.Y, dir.X);
        var head = new StreamGeometry();
        using (var g = head.Open())
        {
            g.BeginFigure(tip, true, true);
            g.LineTo(tip - dir * 14 * w + side * 7 * w, true, true);
            g.LineTo(tip - dir * 14 * w - side * 7 * w, true, true);
        }
        dc.DrawGeometry(new SolidColorBrush(colour), null, head);
    }

    /// <summary>
    /// Code beside a diagram: a small dark editor with the line just run marked, its text <paramref name="size"/> high
    /// (the box was made to hold it at that size).
    /// </summary>
    private Rect DrawCodeBeside(DrawingContext dc, Scene s, Rect box, int? line, double since, double size)
    {
        var lines = CompositionTimeline.CodeLines(s);
        double lineH = size * 1.5;
        double h = Math.Min(box.Height, lines.Length * lineH + 2 * size);
        var panel = new Rect(box.X, box.Y + (box.Height - h) / 2, box.Width, h);
        dc.DrawRoundedRectangle(new SolidColorBrush(CodeBack), new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1.2 * U), panel, 8 * U, 8 * U);
        double top = panel.Y + size, x = panel.X + 0.8 * size + size * 0.6 * 3;
        if (line is { } n && n >= 1 && n <= lines.Length)
            DrawLineMark(dc, new Rect(panel.X + 4 * U, top + (n - 1) * lineH - size * 0.15, panel.Width - 8 * U, lineH), _poster ? 1 : Math.Clamp(since / 0.25, 0, 1), false);
        var keywords = Keywords(s.Language);
        for (int i = 0; i < lines.Length; i++)
        {
            double y = top + i * lineH;
            var digits = (i + 1).ToString(CultureInfo.InvariantCulture);
            var number = Laid(("#" + digits, size, false, null), () => [(Text(digits, size, LineNumberInk, Code, 200, 1), 0)]);
            DrawLaid(dc, number, new Point(x - number.Width - size, y));
            DrawCodeLine(dc, WithMathsInComment(lines[i], keywords), new Point(x, y), size, keywords);
        }
        return panel;
    }

    // ------------------------------------------------------------------ a change to code

    /// <summary>
    /// The lines of a code change: kept lines stay still; lines taken out are tinted orange, struck through and marked
    /// ✗, then close up; the new lines open one at a time, are typed in, and stay tinted blue with a ✓.
    /// </summary>
    /// <summary>
    /// Line numbers in the dark code window: dimmer than the code, yet 4.5 : 1 against the window and against the amber
    /// tint of a marked line (5.3 : 1 there), so they still read at small sizes.
    /// </summary>
    private static readonly Brush LineNumberInk = Frozen(new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xAD)));

    /// <summary>
    /// How strong the amber tint of a marked line is in a dark window (out of 255). Stronger, it lightens the line enough
    /// that keywords, comments and line numbers drop under 4.5 : 1; the bar at the left keeps the mark plain to see.
    /// </summary>
    private const int MarkTintAlpha = 0x2A;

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
                var laidNumber = Laid(("#" + digits, size, false, null), () => [(Text(digits, size, LineNumberInk, Code, 200, 1), 0)]);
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
    /// The countdowns placed on a scene (and a card's own ring, unless the card is drawn in two columns: then it sits
    /// beside the words, see DrawPictureCard): a ring at the top right, bottom right or middle, with its own words under it.
    /// </summary>
    private void DrawCountdowns(DrawingContext dc, int index, Scene s, double seen)
    {
        foreach (var mark in _timeline.Countdowns(index))
        {
            // A card in two columns draws its own ring beside its words; every other scene gets this one, whatever its layout says.
            if (mark.Card && s.Kind == SceneKind.Card && FormOf(s) == CardForm.Columns) continue;
            double elapsed = seen - mark.Start;
            double appear = _poster ? 1
                : mark.Card ? VideoPlan.Ease(Math.Clamp((seen - 0.2) / 0.6, 0, 1))
                : VideoPlan.Ease(Math.Clamp((elapsed + 0.5) / 0.4, 0, 1)) * Math.Clamp((mark.Seconds + 1.2 - elapsed) / 0.4, 0, 1);
            // A question, gap or bug that shows its own answer: the ring leaves as the answer comes.
            if (mark.Card && !_poster && (_timeline.RevealAt(index) ?? (s.Bug ? _timeline.Lesson(index)?.Diff?.ChangeAt : null)) is { } answered)
                appear *= Math.Clamp(1 - (seen - answered) / 0.4, 0, 1);
            if (appear <= 0) continue;
            bool middle = mark.Place == TextPlace.Center;
            var (centre, r, labelWidth, labelSize) = CountdownSpot(index, mark);
            if (middle)
            {
                // Over the middle of the screen: the picture dims a little behind it, so the ring reads.
                dc.PushOpacity(appear * 0.45);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x05, 0x08, 0x10)), null, new Rect(0, 0, _width, _height));
                dc.Pop();
            }
            DrawCountdownRing(dc, mark.Seconds, _poster ? -1 : elapsed, mark.Label, centre, r, appear, labelWidth, labelSize);
        }
    }

    /// <summary>
    /// Where a countdown's ring goes and how large, and the column its words take under it. A ring in a corner keeps
    /// its words to its own narrow column (two lines at most), so the room it takes is small and known before it shows.
    /// </summary>
    private (Point Centre, double R, double LabelWidth, double LabelSize) CountdownSpot(int index, CompositionTimeline.CountdownMark mark)
    {
        double bottom = SafeBottom - (C.Canvas.Captions ? CaptionRoom : 60 * U);
        if (mark.Place == TextPlace.Center) return (new Point(_width / 2, (SafeTop + bottom) / 2 - 20 * U), 150 * U, _width * 0.6, 30 * U);
        double r = 74 * U, column = 252 * U, size = 24 * U, x = SafeRight - 40 * U - column / 2, left = x - column / 2;
        if (mark.Place is TextPlace.Top or TextPlace.TopRight) return (new Point(x, TopRightFrom(index, left, TopMargin(44 * U)) + r), r, column, size);
        // At the bottom: high enough for its words, on one line or two, to end above the captions (and a 3D presenter there).
        return (new Point(x, BottomRightTo(index, left, bottom) - 12 * U - CountdownWordsHeight(mark, column, size) - 1.22 * r), r, column, size);
    }

    /// <summary>The most room a countdown's words take: its own, or each of the words it shows as it runs.</summary>
    private double CountdownWordsHeight(CompositionTimeline.CountdownMark mark, double width, double size) =>
        (mark.Label is { Length: > 0 } own ? new[] { own } : new[] { C.Phrase("Get ready to think"), C.Phrase("Think it through"), C.Phrase("Answer next") })
            .Max(w => Text(w, size, Brushes.White, SemiBold, width, 2).Height);

    /// <summary>What a countdown in a corner covers while it shows: its ring as it pulses, and its words on their band.</summary>
    private Rect CountdownRoom(int index, CompositionTimeline.CountdownMark mark)
    {
        var (centre, r, column, size) = CountdownSpot(index, mark);
        double top = centre.Y - r * 1.12, bottom = centre.Y + r * 1.22 + CountdownWordsHeight(mark, column, size) + 4 * U;
        return new Rect(centre.X - column / 2 - 14 * U, top, column + 28 * U, bottom - top);
    }

    // ------------------------------------------------------------------ room kept for labels

    private readonly Dictionary<int, Rect> _lessonAreas = new();

    /// <summary>
    /// Where a code, console, memory or diagram scene draws: the content area, less the room taken by the key-term
    /// labels and a countdown in a corner that show over it, so neither covers a window's title or its text. Worked out
    /// once for the whole scene, so the window never jumps when a label comes or goes, and only when what the scene
    /// holds would run under one; the room is taken from the side that leaves the content largest. Scenes in a row
    /// that show the same window (one file with different lines marked) keep the room any of them needs, so the
    /// window stays still from one to the next, unless that would make this scene's code clearly smaller (by more
    /// than <see cref="SharedRoomCost"/>): then it takes only its own, and the window glides there (see LessonAreaAt).
    /// </summary>
    private Rect LessonArea(int index)
    {
        if (_lessonAreas.TryGetValue(index, out var known)) return known;
        var s = C.Scenes[index];
        var own = ClearOf(index, s, Rooms(new[] { index }));
        // A label that would make the code much smaller, shown for only part of the scene: the window rests large and
        // makes room only while the label shows (see LessonAreaAt).
        if (s.Kind == SceneKind.Code && LabelTimes(index) is { Count: > 0 } times)
        {
            var free = ClearOf(index, s, new List<Rect>());
            double length = _timeline.Lengths[index];
            double busy = times.Sum(x => Math.Max(0, Math.Min(length, x.To) - Math.Max(0, x.From)));
            if (Fill(index, s, own) < Fill(index, s, free) * (1 - BreatheCost) && busy < length * 0.6)
            {
                _breaths[index] = (free, own, times);
                return _lessonAreas[index] = free;
            }
        }
        var window = SameWindow(index).ToList();
        if (window.Count > 1)
        {
            var shared = ClearOf(index, s, Rooms(window));
            if (Fill(index, s, shared) >= Fill(index, s, own) * (1 - SharedRoomCost)) own = shared;
        }
        return _lessonAreas[index] = own;
    }

    /// <summary>How much smaller a scene's code may be to keep its window still with the scenes beside it (0.06: 6 %).</summary>
    private const double SharedRoomCost = 0.06;

    /// <summary>
    /// How much smaller a scene's code may be made for the whole scene to keep clear of a label shown for part of it
    /// (0.08: 8 %); beyond that the window makes room only while the label shows.
    /// </summary>
    private const double BreatheCost = 0.08;

    /// <summary>Code scenes whose window makes room only while a label shows: where it rests, where it goes, and when (seconds into the scene).</summary>
    private readonly Dictionary<int, (Rect Resting, Rect Room, List<(double From, double To)> Times)> _breaths = new();

    /// <summary>When the key-term labels and corner countdowns of a scene show, in seconds into the scene.</summary>
    private List<(double From, double To)> LabelTimes(int index)
    {
        var list = new List<(double From, double To)>();
        double start = _timeline.Starts[index], length = _timeline.Lengths[index];
        if (C.Terms is { Count: > 0 })
            foreach (var (term, at) in _timeline.TermTimes())
                if (at is { } a && a < start + length && a + KeyTerms.Seconds(term) > start)
                    list.Add((a - start, a - start + KeyTerms.Seconds(term)));
        foreach (var m in _timeline.Countdowns(index).Where(m => m.Place != TextPlace.Center))
            list.Add(m.Card ? (0, length) : (m.Start - 0.5, m.Start + m.Seconds + 1.2));
        return list;
    }

    /// <summary>How long a window takes to glide to its place when the scene before showed it elsewhere.</summary>
    internal const double GlideSeconds = 0.6;

    /// <summary>
    /// Where a lesson scene draws at a moment: its own area, after a glide from where the scene before had the same
    /// window, when that was elsewhere.
    /// </summary>
    private Rect LessonAreaAt(int index, double local)
    {
        var area = LessonArea(index);
        if (!_poster && _breaths.TryGetValue(index, out var breath))
        {
            // In just before the label comes (or at once, for one there from the start), out just after it goes.
            double w = 0;
            foreach (var (from, to) in breath.Times)
            {
                double come = from <= GlideSeconds ? 1 : VideoPlan.Ease(Math.Clamp((local - (from - GlideSeconds)) / GlideSeconds, 0, 1));
                double go = VideoPlan.Ease(Math.Clamp((to + GlideSeconds - local) / GlideSeconds, 0, 1));
                w = Math.Max(w, Math.Min(come, go));
            }
            area = Between(breath.Resting, breath.Room, w);
        }
        if (index == 0 || _poster || local >= GlideSeconds || !SameWindow(index).Contains(index - 1)) return area;
        var before = LessonAreaAt(index - 1, _timeline.Lengths[index - 1]);
        if (before == area) return area;
        return Between(before, area, VideoPlan.Ease(Math.Clamp(local / GlideSeconds, 0, 1)));
    }

    private static Rect Between(Rect a, Rect b, double e) =>
        e <= 0 ? a : e >= 1 ? b : new Rect(a.X + (b.X - a.X) * e, a.Y + (b.Y - a.Y) * e, a.Width + (b.Width - a.Width) * e, a.Height + (b.Height - a.Height) * e);

    /// <summary>The rooms the key-term labels and corner countdowns take over these scenes.</summary>
    private List<Rect> Rooms(IEnumerable<int> scenes)
    {
        var rooms = new List<Rect>();
        foreach (int i in scenes)
        {
            rooms.Add(TermRoom(i));
            rooms.AddRange(_timeline.Countdowns(i).Where(m => m.Place != TextPlace.Center).Select(m => CountdownRoom(i, m)));
        }
        return rooms;
    }

    /// <summary>The content area less <paramref name="rooms"/>, where they would cover what the scene holds.</summary>
    private Rect ClearOf(int index, Scene s, List<Rect> rooms)
    {
        var area = ContentAreaFor(s);
        foreach (var room in rooms.Where(r => !r.IsEmpty))
        {
            var clear = room;
            clear.Inflate(24 * U, 24 * U);
            if (!Held(index, s, area).IntersectsWith(clear)) continue;
            double midX = area.X + area.Width / 2, midY = area.Y + area.Height / 2;
            var ways = new List<Rect>();
            if (clear.Y <= midY && clear.Bottom < area.Bottom) ways.Add(new Rect(area.X, clear.Bottom, area.Width, area.Bottom - clear.Bottom));
            if (clear.Bottom >= midY && clear.Y > area.Y) ways.Add(new Rect(area.X, area.Y, area.Width, clear.Y - area.Y));
            if (clear.X <= midX && clear.Right < area.Right) ways.Add(new Rect(clear.Right, area.Y, area.Right - clear.Right, area.Height));
            if (clear.Right >= midX && clear.X > area.X) ways.Add(new Rect(area.X, area.Y, clear.X - area.X, area.Height));
            // Never so little room that the content is lost: then it stays, under the label for a moment.
            ways.RemoveAll(w => w.Width < area.Width * 0.45 || w.Height < area.Height * 0.45);
            if (ways.Count > 0) area = ways.MaxBy(w => Fill(index, s, w));
        }
        return Centred(index, s, area, ContentAreaFor(s), rooms);
    }

    /// <summary>
    /// Content moved aside for a label, brought back toward the middle of the whole room as far as it can go without
    /// running under one: a window that only needed to clear a label at the left is not left off to the right.
    /// </summary>
    private Rect Centred(int index, Scene s, Rect area, Rect whole, List<Rect> rooms)
    {
        if (area == whole) return area;
        var held = Held(index, s, area);
        if (held == area) return area;   // content that fills its room (a console, a diagram) stays where it was put
        var toMiddle = new Vector(whole.X + whole.Width / 2 - (held.X + held.Width / 2), whole.Y + whole.Height / 2 - (held.Y + held.Height / 2));
        // Only along the side given up: back across the room taken, not into the room kept.
        if (area.Width >= whole.Width - 0.5) toMiddle.X = 0;
        if (area.Height >= whole.Height - 0.5) toMiddle.Y = 0;
        for (double t = 1; t > 0.001; t -= 0.05)
        {
            var moved = held;
            moved.Offset(toMiddle * t);
            bool inside = moved.Left >= whole.Left - 0.5 && moved.Right <= whole.Right + 0.5 && moved.Top >= whole.Top - 0.5 && moved.Bottom <= whole.Bottom + 0.5;
            bool clear = rooms.Where(r => !r.IsEmpty).All(r => { var c = r; c.Inflate(24 * U, 24 * U); return !moved.IntersectsWith(c); });
            if (inside && clear) return Rect.Offset(area, toMiddle * t);
        }
        return area;
    }

    /// <summary>
    /// The scenes in a row with <paramref name="index"/> that show the same window: code or a console of one title
    /// (and a picture beside the code in all or none). Other scenes stand alone.
    /// </summary>
    private IEnumerable<int> SameWindow(int index)
    {
        var s = C.Scenes[index];
        bool Same(int i) => i >= 0 && i < C.Scenes.Count && C.Scenes[i] is var o && o.Kind == s.Kind && s.Kind is SceneKind.Code or SceneKind.Terminal
            && string.Equals(o.Title, s.Title, StringComparison.Ordinal) && string.IsNullOrEmpty(o.Image) == string.IsNullOrEmpty(s.Image);
        int first = index, last = index;
        while (Same(first - 1)) first--;
        while (Same(last + 1)) last++;
        return Enumerable.Range(first, last - first + 1);
    }

    /// <summary>What a scene's content covers when drawn in <paramref name="area"/>: a code window or a memory diagram only where it is, the rest all of it.</summary>
    private Rect Held(int index, Scene s, Rect area)
    {
        switch (s.Kind)
        {
            case SceneKind.Code:
                var (panel, _, picture, _) = CodeWindowIn(index, s, area);
                if (!picture.IsEmpty && picture.Width > 0) panel.Union(picture);
                return panel;
            case SceneKind.Memory when s.Steps.Count > 0:
                return LayOutMemory(MemoryOf(s).Needs, area).Bounds;
            default:
                return area;
        }
    }

    /// <summary>How large a scene's content is in <paramref name="area"/>, to choose between ways round a label: a code window's text size, a memory diagram's scale, else the room itself.</summary>
    private double Fill(int index, Scene s, Rect area) => s.Kind switch
    {
        SceneKind.Code => CodeWindowIn(index, s, area).Size,
        SceneKind.Memory when s.Steps.Count > 0 => LayOutMemory(MemoryOf(s).Needs, area).K,
        _ => area.Width * area.Height,
    };

    /// <summary>
    /// For checks: where a lesson scene draws while its labels show, the rooms they take, what its content covers, and
    /// (for a memory scene) its scale.
    /// </summary>
    internal (Rect Area, Rect Terms, IReadOnlyList<Rect> Countdowns, Rect Held, double Scale) RoomsOf(int index)
    {
        var s = C.Scenes[index];
        var area = LessonArea(index);
        if (_breaths.TryGetValue(index, out var breath)) area = breath.Room;
        return (area, TermRoom(index), _timeline.Countdowns(index).Where(m => m.Place != TextPlace.Center).Select(m => CountdownRoom(index, m)).ToList(),
            Held(index, s, area), s.Kind == SceneKind.Memory && s.Steps.Count > 0 ? LayOutMemory(MemoryOf(s).Needs, area).K : 1);
    }

    /// <summary>The room the key-term labels take over a scene: at the most that show at once (empty when none shows).</summary>
    private Rect TermRoom(int index)
    {
        if (C.Terms is not { Count: > 0 }) return Rect.Empty;
        double start = _timeline.Starts[index], end = start + _timeline.Lengths[index];
        var shown = TermsIn(index);
        var room = Rect.Empty;
        foreach (var (_, at) in shown)
        {
            double when = Math.Clamp(at, start, end);
            var together = shown.Where(x => x.At <= when && when < x.At + KeyTerms.Seconds(x.Term)).Select(x => TermLabel(x.Term).Box).ToList();
            if (together.Count == 0) continue;
            // From where a label slides in from to where it stops, as wide as the widest.
            var aside = TermsAside(when, index);
            room.Union(new Rect(16 * U + aside.X, TermsTop(when, index) + aside.Y, 24 * U + together.Max(b => b.Width), together.Sum(b => b.Height) + 12 * U * (together.Count - 1)));
        }
        return room;
    }

    /// <summary>The key terms whose labels show at some time in a scene, and when each begins (seconds into the video).</summary>
    private List<(KeyTerm Term, double At)> TermsIn(int index)
    {
        double start = _timeline.Starts[index], end = start + _timeline.Lengths[index];
        return _timeline.TermTimes().Where(x => x.At is { } at && at < end && at + KeyTerms.Seconds(x.Term) > start).Select(x => (x.Term, At: x.At!.Value)).ToList();
    }

    /// <summary>How far the key-term labels of a scene move for a presenter at the top left: all of them as far as the widest must.</summary>
    private Vector TermsAside(double time, int scene)
    {
        if (C.Presenter is not { } p || PresenterCorner(p) != Corner.TopLeft || TermsIn(scene) is not { Count: > 0 } terms) return default;
        double tag = C.Scenes[scene].Label is { Length: > 0 } ? 70 * U : 0;   // the scene's tag moves as far as they do
        return BesidePresenter(scene, new Rect(16 * U, TermsTop(time, scene) - tag, 24 * U + terms.Max(x => TermLabel(x.Term).Box.Width), 1));
    }

    /// <summary>A key term's label: the term, what it means, and the size of the box they sit in.</summary>
    private (FormattedText Name, FormattedText Meaning, Size Box) TermLabel(KeyTerm term)
    {
        var name = Text(term.Term, 30 * U, Brushes.White, Bold, 560 * U, 1);
        var meaning = Text(term.Meaning, 23 * U, new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)), Regular, 560 * U, 2);
        double pad = 16 * U, bar = 6 * U;
        return (name, meaning, new Size(bar + pad * 2 + Math.Max(name.Width, meaning.Width), pad * 1.6 + name.Height + meaning.Height));
    }

    /// <summary>Where the first key-term label sits at <paramref name="time"/>: below the chapter sign when one shows, and below the scene's own tag.</summary>
    private double TermsTop(double time, int scene)
    {
        bool signpost = C.Canvas.ShowsSign && !OpeningOrClosing(scene) && _timeline.ChapterAt(time) is not null;
        return TopMargin(signpost ? 90 * U : 36 * U) + (C.Scenes[scene].Label is { Length: > 0 } ? 70 * U : 0);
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
        Put(dc, number, new Point(centre.X - number.Width / 2, centre.Y - number.Height / 2));
        dc.Pop();
        string words = label is { Length: > 0 } own ? own : C.Phrase(elapsed < 0 ? "Get ready to think" : running ? "Think it through" : "Answer next");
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
        Put(dc, caption, new Point(x, y));
        dc.Pop();
    }

    // ------------------------------------------------------------------ key terms

    /// <summary>
    /// A key term the first time it is said: a small label at the top left (the term, and what it means), sliding in
    /// for a moment, clear of the captions below and of the screen's middle.
    /// </summary>
    private void DrawTerms(DrawingContext dc, double time, int scene)
    {
        // Below the chapter sign when one is showing, else near the top; a code, console, memory or diagram scene keeps
        // this room clear (see LessonArea).
        var aside = TermsAside(time, scene);
        double y = TermsTop(time, scene) + aside.Y;
        foreach (var (term, since) in _timeline.TermsAt(time))
        {
            double a = Math.Clamp(since / 0.25, 0, 1) * Math.Clamp((KeyTerms.Seconds(term) - since) / 0.35, 0, 1);
            if (a <= 0) continue;
            var (name, meaning, size) = TermLabel(term);
            double pad = 16 * U, bar = 6 * U;
            var box = new Rect(40 * U - (1 - VideoPlan.Ease(Math.Clamp(since / 0.35, 0, 1))) * 24 * U + aside.X, y, size.Width, size.Height);
            dc.PushOpacity(a);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C)), null, box, 12 * U, 12 * U);
            dc.DrawRoundedRectangle(new SolidColorBrush(Accent), null, new Rect(box.X, box.Y, bar, box.Height), 3 * U, 3 * U);
            Put(dc, name, new Point(box.X + bar + pad, box.Y + pad * 0.7));
            Put(dc, meaning, new Point(box.X + bar + pad, box.Y + pad * 0.7 + name.Height + 2 * U));
            dc.Pop();
            y += box.Height + 12 * U;
        }
    }
}

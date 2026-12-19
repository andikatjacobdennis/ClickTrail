using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Chart scenes: columns, bars, lines, areas, pies, donuts, scatters and histograms that build in part by part, with
/// values called out as they are said. Columns, pies and scatters can be drawn in depth, the camera moving slowly round
/// them. Thin marks with rounded ends, quiet grid lines, a gap in the background's colour between touching marks, and
/// every word in the text's colours (a coloured mark beside a name says which series it is): the figures stand out.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>How a chart is drawn in this frame: its inks, how far it has built, and what is called out.</summary>
    private sealed class ChartPaint
    {
        public Chart Chart = null!;
        public ChartFigures Figures = null!;
        public ChartTimes Times = null!;
        public double Local, Length;
        public bool Poster, Light;
        public Color Surface;
        public Brush Ink = null!, Muted = null!;
        public Pen Grid = null!, Base = null!;
        public Color[] Colours = Array.Empty<Color>();
        /// <summary>The callouts showing: which part (label or point, series) and how far each has come in.</summary>
        public List<(int Part, int Series, double Share, ChartCallout Callout)> Calls = new();
        /// <summary>Where words already are (names, values, callouts) and where the marks are: the trend's name keeps clear of them.</summary>
        public List<Rect> Taken = new();
        public List<Point> Dots = new();
        /// <summary>The trend line once it is fully drawn, to be named last, where it is clear.</summary>
        public (Point A, Point B, Rect Plot)? TrendLine;

        /// <summary>A colour stepped back toward the background (solid, so nothing behind shows through).</summary>
        public Color Dim(Color c, double strength) => Mix(c, Surface, 1 - Math.Clamp(strength, 0, 1));

        /// <summary>How far part <paramref name="i"/> has grown in (0 to 1, eased).</summary>
        public double Grown(int i) => Poster ? 1 : VideoPlan.Ease(Times.Grown(i, Figures.Parts, Local));
        /// <summary>How far the whole build has gone (0 to 1).</summary>
        public double Built => Poster ? 1 : Math.Clamp((Local - Times.BuildStart) / Math.Max(0.01, Times.BuildEnd - Times.BuildStart), 0, 1);
        /// <summary>A part's strength while others are called out: those called out stay, the rest step back.</summary>
        public double Strength(int part, int series)
        {
            if (Calls.Count == 0) return 1;
            double most = Calls.Max(c => c.Share);
            return Calls.Any(c => c.Part == part && (c.Series == series || series < 0)) ? 1 : 1 - 0.6 * most;
        }
        /// <summary>The trend line's share drawn (0 to 1), or 0 before it.</summary>
        public double Trend => Times.Trend is { } at ? (Poster ? 1 : Math.Clamp((Local - at) / ChartTimes.TrendSeconds, 0, 1)) : 0;
    }

    private void DrawChart(DrawingContext dc, int index, Scene s, double local)
    {
        if (s.Chart is not { } chart || _timeline.Lesson(index)?.Chart is not { } times) return;
        var f = Charts.Figures(chart);
        if (f.Series.Count == 0) return;
        var back = ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B));
        bool light = Luminance(back) > 0.5;
        var area = LessonArea(index);
        if (s.Title is { Length: > 0 } heading)
        {
            var t = Text(TitleMarks.Plain(heading), 40 * U, CardText, Bold, area.Width, 1);
            dc.DrawText(t, new Point(area.X + (area.Width - t.Width) / 2, area.Y));
            area = new Rect(area.X, area.Y + t.Height + 28 * U, area.Width, Math.Max(20 * U, area.Height - t.Height - 28 * U));
        }
        var p = new ChartPaint
        {
            Chart = chart, Figures = f, Times = times, Local = local, Length = _timeline.Lengths[index], Poster = _poster, Light = light, Surface = back,
            Ink = CardText, Muted = new SolidColorBrush(light ? Color.FromRgb(0x47, 0x55, 0x69) : Color.FromRgb(0x94, 0xA3, 0xB8)),
            Grid = new Pen(new SolidColorBrush(light ? Color.FromRgb(0xE2, 0xE8, 0xF0) : Color.FromRgb(0x33, 0x41, 0x55)), 1.5 * U),
            Base = new Pen(new SolidColorBrush(light ? Color.FromRgb(0x94, 0xA3, 0xB8) : Color.FromRgb(0x64, 0x74, 0x8B)), 2.5 * U),
        };
        bool slices = chart.Type is ChartKind.Pie or ChartKind.Donut;
        p.Colours = (slices ? Enumerable.Range(0, f.Labels.Count).Select(k => (light ? Charts.LightPalette : Charts.Palette)[k % Charts.Palette.Count])
                : Enumerable.Range(0, f.Series.Count).Select(k => Charts.ColourOf(f, k, light)))
            .Select(x => ColourOf(x, Accent)).ToArray();
        for (int k = 0; k < chart.Callouts.Count && k < times.Callouts.Count; k++)
        {
            var (from, to) = times.Callouts[k];
            double share = _poster ? (k == chart.Callouts.Count - 1 ? 1 : 0)
                : Math.Min(Math.Clamp((local - from) / 0.3, 0, 1), double.IsPositiveInfinity(to) ? 1 : Math.Clamp((to - local) / 0.3, 0, 1));
            if (share <= 0) continue;
            var c = chart.Callouts[k];
            int series = c.Series is { } name ? Math.Max(0, f.Series.ToList().FindIndex(x => x.Name == name)) : 0;
            int part = chart.Type == ChartKind.Scatter ? (c.Point ?? 1) - 1 : f.Labels.ToList().IndexOf(c.Label ?? "");
            if (part >= 0) p.Calls.Add((part, series, VideoPlan.Ease(share), c));
        }
        _chart = p;
        switch (chart.Type)
        {
            case ChartKind.Pie or ChartKind.Donut when chart.Depth: DrawPieDeep(dc, p, area); break;
            case ChartKind.Pie or ChartKind.Donut: DrawPie(dc, p, area); break;
            case ChartKind.Scatter when chart.Depth: DrawScatterDeep(dc, p, area); break;
            case ChartKind.Scatter: DrawScatter(dc, p, area); break;
            case ChartKind.Column when chart.Depth: DrawColumnsDeep(dc, p, area); break;
            default: DrawPlotted(dc, p, area); break;
        }
        if (p.TrendLine is { } trend) DrawTrendName(dc, p, trend.A, trend.B, trend.Plot);
        _chart = null;
    }

    /// <summary>The chart being drawn, so that a callout can say where its panel went.</summary>
    private ChartPaint? _chart;

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;

    private static Color Mix(Color a, Color b, double t) =>
        Color.FromArgb(a.A, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static Color Faded(Color c, double strength) => Color.FromArgb((byte)(c.A * Math.Clamp(strength, 0, 1)), c.R, c.G, c.B);

    // ------------------------------------------------------------------ legend and callouts

    /// <summary>A row of the series' names, each after a small square of its colour, at the top of the room; its height.</summary>
    private double DrawLegend(DrawingContext dc, ChartPaint p, Rect room)
    {
        if (p.Figures.Series.Count < 2) return 0;
        double x = room.X, y = room.Y, square = 20 * U, bottom = room.Y;
        for (int i = 0; i < p.Figures.Series.Count; i++)
        {
            var t = Text(p.Figures.Series[i].Name, 28 * U, p.Ink, Regular, room.Width * 0.45, 1);
            if (x > room.X && x + square + 10 * U + t.Width > room.Right) { x = room.X; y = bottom + 8 * U; }
            dc.DrawRoundedRectangle(new SolidColorBrush(p.Colours[i]), null, new Rect(x, y + (t.Height - square) / 2, square, square), 4 * U, 4 * U);
            dc.DrawText(t, new Point(x + square + 10 * U, y));
            x += square + 10 * U + t.Width + 30 * U;
            bottom = Math.Max(bottom, y + t.Height);
        }
        return bottom - room.Y + 22 * U;
    }

    /// <summary>
    /// A value called out: its words on a dark panel edged in the series' colour, with a point to the mark, above it
    /// (or below when there is no room), rising a little as it comes.
    /// </summary>
    private void DrawChartCallout(DrawingContext dc, string words, Point at, Color edge, double share, Rect within, bool below = false)
    {
        var t = Text(words, 32 * U, Brushes.White, SemiBold, 560 * U, 2);
        double pad = 16 * U, tip = 14 * U;
        double w = t.Width + pad * 2, h = t.Height + pad * 1.2;
        if (!below && at.Y - tip - h < within.Top) below = true;
        double x = Math.Clamp(at.X - w / 2, within.Left, Math.Max(within.Left, within.Right - w));
        double y = below ? at.Y + tip + 6 * U : at.Y - tip - h - 6 * U;
        y += (below ? -1 : 1) * (1 - share) * 12 * U;
        dc.PushOpacity(share);
        var panel = new Rect(x, y, w, h);
        _chart?.Taken.Add(panel);
        var fill = new SolidColorBrush(Color.FromArgb(0xF0, 0x0B, 0x11, 0x1C));
        var pen = new Pen(new SolidColorBrush(edge), 2.5 * U);
        dc.DrawRoundedRectangle(fill, pen, panel, 10 * U, 10 * U);
        double px = Math.Clamp(at.X, panel.Left + 14 * U, panel.Right - 14 * U);
        var pointer = new StreamGeometry();
        using (var g = pointer.Open())
        {
            double edgeY = below ? panel.Top + 1.5 * U : panel.Bottom - 1.5 * U, tipY = below ? panel.Top - tip : panel.Bottom + tip;
            g.BeginFigure(new Point(px - tip * 0.8, edgeY), true, true);
            g.LineTo(new Point(px, tipY), true, true);
            g.LineTo(new Point(px + tip * 0.8, edgeY), true, true);
        }
        pointer.Freeze();
        dc.DrawGeometry(fill, null, pointer);
        dc.DrawLine(pen, new Point(px - tip * 0.8, below ? panel.Top - tip * 0 : panel.Bottom), new Point(px, below ? panel.Top - tip : panel.Bottom + tip));
        dc.DrawLine(pen, new Point(px, below ? panel.Top - tip : panel.Bottom + tip), new Point(px + tip * 0.8, below ? panel.Top : panel.Bottom));
        dc.DrawText(t, new Point(panel.X + pad, panel.Y + pad * 0.6));
        dc.Pop();
    }

    /// <summary>What a callout says: its own words, else the value (and, for a scatter, the point's label or its x and y).</summary>
    private static string CalloutWords(ChartPaint p, ChartCallout c, double value, double? x = null)
    {
        if (c.Text is { Length: > 0 } own) return own;
        if (x is { } px) return Charts.Format(px, new Chart()) + ", " + Charts.Format(value, p.Chart);
        return Charts.Format(value, p.Chart);
    }

    // ------------------------------------------------------------------ columns, bars, lines, areas, histograms

    /// <summary>A rectangle with the two corners of one side rounded: the data end of a bar (0 top, 1 right, 2 bottom, 3 left).</summary>
    private static Geometry DataEnd(Rect r, double radius, int side)
    {
        radius = Math.Max(0, Math.Min(radius, Math.Min(r.Width, r.Height) / 2));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            bool tl = side is 0 or 3, tr = side is 0 or 1, br = side is 1 or 2, bl = side is 2 or 3;
            var size = new Size(radius, radius);
            ctx.BeginFigure(new Point(r.Left + (tl ? radius : 0), r.Top), true, true);
            ctx.LineTo(new Point(r.Right - (tr ? radius : 0), r.Top), true, false);
            if (tr && radius > 0) ctx.ArcTo(new Point(r.Right, r.Top + radius), size, 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(r.Right, r.Bottom - (br ? radius : 0)), true, false);
            if (br && radius > 0) ctx.ArcTo(new Point(r.Right - radius, r.Bottom), size, 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(r.Left + (bl ? radius : 0), r.Bottom), true, false);
            if (bl && radius > 0) ctx.ArcTo(new Point(r.Left, r.Bottom - radius), size, 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(r.Left, r.Top + (tl ? radius : 0)), true, false);
            if (tl && radius > 0) ctx.ArcTo(new Point(r.Left + radius, r.Top), size, 0, false, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    /// <summary>Column, bar, line, area and histogram charts: a value axis with round ticks, the labels along the other.</summary>
    private void DrawPlotted(DrawingContext dc, ChartPaint p, Rect room)
    {
        var c = p.Chart;
        var f = p.Figures;
        bool across = c.Type == ChartKind.Bar, lines = c.Type is ChartKind.Line or ChartKind.Area, hist = c.Type == ChartKind.Histogram;
        int n = f.Labels.Count, m = f.Series.Count;
        if (n == 0) return;
        bool stacked = c.Stacked && c.Type is ChartKind.Column or ChartKind.Bar or ChartKind.Area;
        double? Value(int j, int i) => i < f.Series[j].Values.Count ? f.Series[j].Values[i] : null;

        // The value axis: from zero for bars, columns and areas; stacked, up to the tallest stack.
        double lo = double.MaxValue, hi = double.MinValue;
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int j = 0; j < m; j++)
                if (Value(j, i) is { } v)
                {
                    if (stacked) sum += Math.Max(0, v);
                    else { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                }
            if (stacked) { lo = Math.Min(lo, 0); hi = Math.Max(hi, sum); }
        }
        if (lo > hi) (lo, hi) = (0, 1);
        var (min, max, step) = Charts.Axis(lo, hi, c.Type != ChartKind.Line, 5, c.Min, c.Max);
        var ticks = new List<double>();
        for (double v = min; v <= max + step * 1e-6; v += step) ticks.Add(Math.Round(v, 9));
        var tickTexts = ticks.Select(v => Text(Charts.Format(v, c, true), 26 * U, p.Muted, Regular, 400 * U, 1)).ToList();

        // Names at the ends of a few lines take the legend's place.
        bool endNames = lines && m is >= 2 and <= 4;
        double legend = endNames ? 0 : DrawLegend(dc, p, room);
        room = new Rect(room.X, room.Y + legend, room.Width, Math.Max(40 * U, room.Height - legend));
        var yTitle = c.YTitle is { Length: > 0 } yt ? Text(yt, 26 * U, p.Muted, SemiBold, room.Height * 0.8, 1) : null;
        var xTitle = c.XTitle is { Length: > 0 } xt ? Text(xt, 26 * U, p.Muted, SemiBold, room.Width * 0.8, 1) : null;
        double endRoom = endNames ? f.Series.Max(x => Text(x.Name, 28 * U, p.Ink, SemiBold, 400 * U, 1).Width) + 40 * U : 30 * U;

        Rect plot;
        List<FormattedText> labelTexts;
        if (!across)
        {
            double left = room.X + (yTitle is null ? 0 : yTitle.Height + 16 * U) + tickTexts.Max(t => t.Width) + 16 * U;
            double right = room.Right - endRoom;
            double slot = Math.Max(1, (right - left) / n);
            // The labels along the bottom, smaller when they are long, and cut short when even that is not enough.
            double widest = f.Labels.Max(l => Text(l, 26 * U, p.Muted, Regular, 100000, 1).Width);
            double size = Math.Clamp(26 * U * slot * 0.92 / Math.Max(1, widest), 20 * U, 26 * U);
            labelTexts = f.Labels.Select(l => Text(l, size, p.Muted, Regular, slot * 0.96, 1)).ToList();
            double labelH = labelTexts.Max(t => t.Height);
            double bottom = room.Bottom - labelH - 14 * U - (xTitle is null ? 0 : xTitle.Height + 12 * U);
            plot = new Rect(left, room.Y + 12 * U, Math.Max(10, right - left), Math.Max(10, bottom - room.Y - 12 * U));
        }
        else
        {
            labelTexts = f.Labels.Select(l => Text(l, 26 * U, p.Muted, Regular, room.Width * 0.28, 1)).ToList();
            double left = room.X + labelTexts.Max(t => t.Width) + 18 * U;
            double tickH = tickTexts.Max(t => t.Height);
            double bottom = room.Bottom - tickH - 12 * U - (xTitle is null ? 0 : xTitle.Height + 12 * U);
            plot = new Rect(left, room.Y + 12 * U, Math.Max(10, room.Right - 40 * U - left), Math.Max(10, bottom - room.Y - 12 * U));
        }
        double V(double v) => across ? plot.Left + (v - min) / (max - min) * plot.Width : plot.Bottom - (v - min) / (max - min) * plot.Height;
        double zero = V(Math.Clamp(0, min, max));

        // Grid lines at the ticks, the line at zero stronger; their values beside them.
        for (int k = 0; k < ticks.Count; k++)
        {
            double at = V(ticks[k]);
            var pen = Math.Abs(ticks[k]) < step * 1e-6 || k == 0 ? p.Base : p.Grid;
            if (across)
            {
                dc.DrawLine(pen, new Point(at, plot.Top), new Point(at, plot.Bottom));
                dc.DrawText(tickTexts[k], new Point(at - tickTexts[k].Width / 2, plot.Bottom + 10 * U));
            }
            else
            {
                dc.DrawLine(pen, new Point(plot.Left, at), new Point(plot.Right, at));
                dc.DrawText(tickTexts[k], new Point(plot.Left - 14 * U - tickTexts[k].Width, at - tickTexts[k].Height / 2));
            }
        }
        if (yTitle is not null)
        {
            dc.PushTransform(new RotateTransform(-90, room.X, plot.Top + plot.Height / 2));
            dc.DrawText(yTitle, new Point(room.X - yTitle.Width / 2, plot.Top + plot.Height / 2));
            dc.Pop();
        }
        if (xTitle is not null) dc.DrawText(xTitle, new Point(plot.Left + (plot.Width - xTitle.Width) / 2, room.Bottom - xTitle.Height));

        double slotSize = (across ? plot.Height : plot.Width) / n;
        double Centre(int i) => (across ? plot.Top : plot.Left) + slotSize * (i + 0.5);
        for (int i = 0; i < n; i++)
        {
            var t = labelTexts[i];
            if (across) dc.DrawText(t, new Point(plot.Left - 16 * U - t.Width, Centre(i) - t.Height / 2));
            else if (hist) { }   // a histogram's bins are named by their edges, below
            else dc.DrawText(t, new Point(Centre(i) - t.Width / 2, plot.Bottom + 12 * U));
        }
        if (hist) DrawBinEdges(dc, p, plot, f.Labels, slotSize, labelTexts.Count > 0 ? labelTexts[0].Height : 22 * U);

        var marks = new List<(int Part, int Series, Point At, double Value, Rect Box)>();
        // The marks stay inside the plot when "min" or "max" cut the figures short (with room past the value end
        // for a bar's value, none past the axis it stands on); lines keep to the chart's room, which holds their names.
        // (The axis line itself is 2.5 wide: the clip leaves room for all of it.)
        var keep = !lines ? (across ? new Rect(plot.X - 2 * U, plot.Y - 4 * U, plot.Width + 18 * U, plot.Height + 8 * U)
                                    : new Rect(plot.X - 4 * U, plot.Y - 16 * U, plot.Width + 8 * U, plot.Height + 18 * U))
            : room;
        dc.PushClip(new RectangleGeometry(keep));
        if (!lines) DrawBars(dc, p, plot, across, hist, stacked, n, m, Value, V, zero, slotSize, Centre, marks);
        else DrawLines(dc, p, plot, stacked, n, m, Value, V, zero, Centre, endNames, marks);
        dc.Pop();

        // Every value at its mark, when asked for. In a stack each part's value is written inside it (where it fits),
        // in an ink that reads on its colour, and the stack's total above it.
        bool inside = stacked && !lines;
        if (c.Values)
        {
            foreach (var (part, series, at, value, box) in marks)
            {
                if (p.Grown(part) < 0.98 || p.Calls.Any(x => x.Part == part && x.Series == series)) continue;
                if (inside)
                {
                    var colour = p.Dim(p.Colours[series % p.Colours.Length], p.Strength(part, series));
                    var w = Text(Charts.Format(value, c), 24 * U, ContrastOn(colour), SemiBold, 300 * U, 1);
                    if (w.Width + 10 * U > box.Width || w.Height + 6 * U > box.Height) continue;
                    var spot = new Point(box.X + (box.Width - w.Width) / 2, box.Y + (box.Height - w.Height) / 2);
                    dc.DrawText(w, spot);
                    p.Taken.Add(new Rect(spot, new Size(w.Width, w.Height)));
                    continue;
                }
                var t = Text(Charts.Format(value, c), 26 * U, p.Ink, SemiBold, 300 * U, 1);
                var place = across ? new Point(at.X + 10 * U, at.Y - t.Height / 2) : new Point(at.X - t.Width / 2, at.Y - t.Height - 8 * U);
                dc.PushOpacity(p.Strength(part, series));
                dc.DrawText(t, place);
                dc.Pop();
                p.Taken.Add(new Rect(place, new Size(t.Width, t.Height)));
            }
            if (inside)
                foreach (var stack in marks.GroupBy(x => x.Part))
                {
                    if (p.Grown(stack.Key) < 0.98) continue;
                    var top = stack.MaxBy(x => across ? x.At.X : -x.At.Y);
                    var t = Text(Charts.Format(stack.Sum(x => Math.Max(0, x.Value)), c), 26 * U, p.Ink, Bold, 300 * U, 1);
                    var place = across ? new Point(top.At.X + 10 * U, top.At.Y - t.Height / 2) : new Point(top.At.X - t.Width / 2, top.At.Y - t.Height - 8 * U);
                    dc.PushOpacity(p.Strength(stack.Key, -1));
                    dc.DrawText(t, place);
                    dc.Pop();
                }
        }
        foreach (var call in p.Calls)
            if (marks.Any(x => x.Part == call.Part && x.Series == call.Series))
            {
                var mark = marks.First(x => x.Part == call.Part && x.Series == call.Series);
                DrawChartCallout(dc, CalloutWords(p, call.Callout, mark.Value), mark.At, p.Colours[call.Series % p.Colours.Length], call.Share * p.Grown(call.Part), room);
            }
    }

    /// <summary>A histogram's bin edges under it: the first bin's start, then where each bin ends.</summary>
    private void DrawBinEdges(DrawingContext dc, ChartPaint p, Rect plot, IReadOnlyList<string> bins, double slot, double height)
    {
        var edges = new List<string>();
        foreach (var b in bins)
        {
            var parts = b.Split('–');
            if (edges.Count == 0) edges.Add(parts[0]);
            edges.Add(parts.Length > 1 ? parts[1] : parts[0]);
        }
        // Every edge when they fit, else every second (or third…) one.
        var sample = Text(edges.MaxBy(e => e.Length) ?? "", 24 * U, p.Muted, Regular, 400 * U, 1);
        int every = Math.Max(1, (int)Math.Ceiling((sample.Width + 12 * U) / Math.Max(1, slot)));
        for (int k = 0; k < edges.Count; k += every)
        {
            var t = Text(edges[k], 24 * U, p.Muted, Regular, 400 * U, 1);
            double x = plot.Left + k * slot;
            dc.DrawLine(p.Base, new Point(x, plot.Bottom), new Point(x, plot.Bottom + 6 * U));
            dc.DrawText(t, new Point(x - t.Width / 2, plot.Bottom + 10 * U));
        }
    }

    private void DrawBars(DrawingContext dc, ChartPaint p, Rect plot, bool across, bool hist, bool stacked, int n, int m,
        Func<int, int, double?> value, Func<double, double> V, double zero, double slot, Func<int, double> centre,
        List<(int Part, int Series, Point At, double Value, Rect Box)> marks)
    {
        double gap = 3 * U, most = 64 * U;
        double group = hist ? slot - gap : Math.Min(slot * 0.72, (stacked ? 1 : m) * most + (stacked ? 0 : (m - 1) * gap));
        double thick = hist || stacked ? group : Math.Max(2, (group - (m - 1) * gap) / m);
        var surface = new SolidColorBrush(p.Surface);
        for (int i = 0; i < n; i++)
        {
            double grown = p.Grown(i), from = 0;
            for (int j = 0; j < m; j++)
            {
                if (value(j, i) is not { } v) continue;
                double start = stacked ? from : 0, end = stacked ? from + Math.Max(0, v) : v;
                if (stacked) from = end;
                double a = V(start * grown), b = V(end * grown);
                double offset = hist || stacked ? -group / 2 : -group / 2 + j * (thick + gap);
                double across0 = centre(i) + offset;
                var r = across ? new Rect(Math.Min(a, b), across0, Math.Abs(b - a), thick) : new Rect(across0, Math.Min(a, b), thick, Math.Abs(b - a));
                bool top = j == m - 1 || !stacked || Enumerable.Range(j + 1, m - j - 1).All(k => value(k, i) is not > 0);
                int side = across ? (end >= start ? 1 : 3) : (end >= start ? 0 : 2);
                var colour = p.Dim(p.Colours[j % p.Colours.Length], p.Strength(i, j));
                if (r.Width > 0.5 && r.Height > 0.5)
                {
                    if (top) dc.DrawGeometry(new SolidColorBrush(colour), null, DataEnd(r, 6 * U, side));
                    else dc.DrawRectangle(new SolidColorBrush(colour), null, r);
                    // A thin gap in the background's colour between the parts of a stack.
                    if (stacked && start > 0)
                    {
                        if (across) dc.DrawRectangle(surface, null, new Rect(a - gap / 2, r.Y, gap, r.Height));
                        else dc.DrawRectangle(surface, null, new Rect(r.X, a - gap / 2, r.Width, gap));
                    }
                }
                var tip = across ? new Point(b, r.Y + r.Height / 2) : new Point(r.X + r.Width / 2, b);
                marks.Add((i, j, tip, v, r));
            }
        }
        // The axis line at zero over the bars' feet.
        if (across) dc.DrawLine(p.Base, new Point(zero, plot.Top), new Point(zero, plot.Bottom));
        else dc.DrawLine(p.Base, new Point(plot.Left, zero), new Point(plot.Right, zero));
    }

    private void DrawLines(DrawingContext dc, ChartPaint p, Rect plot, bool stacked, int n, int m,
        Func<int, int, double?> value, Func<double, double> V, double zero, Func<int, double> centre, bool endNames,
        List<(int Part, int Series, Point At, double Value, Rect Box)> marks)
    {
        bool area = p.Chart.Type == ChartKind.Area;
        // The line draws itself from left to right over the build: how far along it has got.
        double reach = n <= 1 ? centre(0) : centre(0) + p.Built * (centre(n - 1) - centre(0));
        var below = new double[n];
        var ends = new List<(int Series, Point At)>();
        for (int j = 0; j < m; j++)
        {
            var points = new List<(int I, Point At, double Value)>();
            for (int i = 0; i < n; i++)
                if (value(j, i) is { } v)
                {
                    double y = stacked ? below[i] + Math.Max(0, v) : v;
                    points.Add((i, new Point(centre(i), V(y)), v));
                }
            var floor = stacked ? below.ToArray() : null;
            if (stacked) for (int i = 0; i < n; i++) if (value(j, i) is { } v) below[i] += Math.Max(0, v);
            if (points.Count == 0) continue;
            // The line between its points counts as covered too, for the trend line's name.
            for (int k = 1; k < points.Count; k++)
                for (double s = 0.25; s < 1; s += 0.25) p.Dots.Add(points[k - 1].At + (points[k].At - points[k - 1].At) * s);
            // The drawn part: every point up to the reach, then part of the way to the next.
            var shown = new List<Point>();
            for (int k = 0; k < points.Count; k++)
            {
                var pt = points[k].At;
                if (pt.X <= reach + 0.01) { shown.Add(pt); continue; }
                if (k > 0)
                {
                    var prev = points[k - 1].At;
                    double t = (reach - prev.X) / Math.Max(0.01, pt.X - prev.X);
                    if (t > 0) shown.Add(new Point(reach, prev.Y + (pt.Y - prev.Y) * t));
                }
                break;
            }
            var colour = p.Colours[j % p.Colours.Length];
            double strength = p.Calls.Count == 0 || p.Calls.Any(x => x.Series == j) ? 1 : 1 - 0.6 * p.Calls.Max(x => x.Share);
            if (shown.Count >= 2 || (shown.Count == 1 && n == 1))
            {
                if (area && shown.Count >= 2)
                {
                    var fill = new StreamGeometry();
                    using (var g = fill.Open())
                    {
                        g.BeginFigure(new Point(shown[0].X, floor is null ? zero : V(floor[points[0].I])), true, true);
                        foreach (var pt in shown) g.LineTo(pt, false, false);
                        double lastX = shown[^1].X;
                        int lastI = Math.Clamp((int)Math.Round((lastX - centre(0)) / Math.Max(0.01, n <= 1 ? 1 : (centre(1) - centre(0)))), 0, n - 1);
                        g.LineTo(new Point(lastX, floor is null ? zero : V(floor[lastI])), false, false);
                        if (floor is not null)
                            for (int k = shown.Count - 1; k >= 0; k--)
                            {
                                int at = Math.Clamp((int)Math.Round((shown[k].X - centre(0)) / Math.Max(0.01, n <= 1 ? 1 : (centre(1) - centre(0)))), 0, n - 1);
                                g.LineTo(new Point(shown[k].X, V(floor[at])), false, false);
                            }
                    }
                    fill.Freeze();
                    dc.DrawGeometry(new SolidColorBrush(Faded(colour, 0.22 * strength)), null, fill);
                }
                var line = new StreamGeometry();
                using (var g = line.Open())
                {
                    g.BeginFigure(shown[0], false, false);
                    for (int k = 1; k < shown.Count; k++) g.LineTo(shown[k], true, true);
                }
                line.Freeze();
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(p.Dim(colour, strength)), 4 * U) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);
            }
            // Points: a dot with a ring of the background as the line reaches it (on short series only; on long ones, the end).
            var ring = new SolidColorBrush(p.Surface);
            foreach (var (i, at, v) in points)
            {
                marks.Add((i, j, at, v, Rect.Empty));
                p.Dots.Add(at);
                if (at.X > reach + 0.01 || (n > 24 && i != points[^1].I)) continue;
                double r = 7 * U;
                dc.DrawEllipse(ring, null, at, r + 3 * U, r + 3 * U);
                dc.DrawEllipse(new SolidColorBrush(p.Dim(colour, strength)), null, at, r, r);
            }
            if (points[^1].At.X <= reach + 0.01) ends.Add((j, points[^1].At));
        }
        // The trend line through the first series: dashed, in the quiet ink, drawn from left to right.
        if (p.Chart.Trend && p.Trend > 0)
        {
            var pts = Enumerable.Range(0, n).Where(i => value(0, i) is not null).Select(i => ((double)i, value(0, i)!.Value)).ToList();
            if (Charts.Fit(pts) is { } fit)
            {
                var a = new Point(centre(0), V(fit.Intercept));
                var b = new Point(centre(n - 1), V(fit.Intercept + fit.Slope * (n - 1)));
                DrawTrend(dc, p, a, b, plot);
            }
        }
        // Names at the ends of the lines, kept apart, each joined to its line's end by a short line.
        if (endNames && ends.Count > 0)
        {
            double fade = p.Poster ? 1 : Math.Clamp((p.Local - p.Times.BuildEnd) / 0.4, 0, 1);
            var names = ends.Select(e => (e.Series, e.At, Text: Text(p.Figures.Series[e.Series].Name, 28 * U, p.Ink, SemiBold, 400 * U, 1))).OrderBy(e => e.At.Y).ToList();
            var ys = names.Select(e => e.At.Y - e.Text.Height / 2).ToList();
            for (int k = 1; k < ys.Count; k++) ys[k] = Math.Max(ys[k], ys[k - 1] + names[k - 1].Text.Height + 4 * U);
            dc.PushOpacity(fade);
            for (int k = 0; k < names.Count; k++)
            {
                var (series, at, text) = names[k];
                double x = at.X + 22 * U;
                dc.DrawLine(new Pen(new SolidColorBrush(p.Colours[series % p.Colours.Length]), 2 * U), new Point(at.X + 10 * U, at.Y), new Point(x - 4 * U, ys[k] + text.Height / 2));
                dc.DrawText(text, new Point(x, ys[k]));
                p.Taken.Add(new Rect(x, ys[k], text.Width, text.Height));
            }
            dc.Pop();
        }
    }

    /// <summary>A trend line from <paramref name="a"/> toward <paramref name="b"/>, as far as it has been drawn, inside the plot; named once it is whole.</summary>
    private void DrawTrend(DrawingContext dc, ChartPaint p, Point a, Point b, Rect plot)
    {
        var end = new Point(a.X + (b.X - a.X) * p.Trend, a.Y + (b.Y - a.Y) * p.Trend);
        var pen = new Pen(p.Muted, 3 * U) { DashStyle = new DashStyle(new[] { 3.0, 2.0 }, 0), DashCap = PenLineCap.Flat };
        dc.PushClip(new RectangleGeometry(plot));
        dc.DrawLine(pen, a, end);
        dc.Pop();
        if (p.Trend >= 1) p.TrendLine = (a, b, plot);
    }

    /// <summary>
    /// The trend line's name beside it, at the place along it (and the side) where it covers the fewest marks and
    /// no other words: near its end when that is clear.
    /// </summary>
    private void DrawTrendName(DrawingContext dc, ChartPaint p, Point a, Point b, Rect plot)
    {
        var t = Text("trend", 26 * U, p.Muted, SemiBold, 200 * U, 1);
        Rect best = Rect.Empty;
        double least = double.MaxValue;
        foreach (double along in new[] { 0.85, 0.7, 0.95, 0.55, 0.4, 0.25 })
            foreach (bool below in new[] { true, false })
            {
                var at = new Point(a.X + (b.X - a.X) * along, a.Y + (b.Y - a.Y) * along);
                double x = Math.Clamp(at.X - t.Width / 2, plot.Left, Math.Max(plot.Left, plot.Right - t.Width));
                double y = Math.Clamp(below ? at.Y + 14 * U : at.Y - 14 * U - t.Height, plot.Top, Math.Max(plot.Top, plot.Bottom - t.Height));
                var r = new Rect(x, y, t.Width, t.Height);
                var room = Rect.Inflate(r, 10 * U, 10 * U);
                double cost = p.Taken.Count(k => k.IntersectsWith(Rect.Inflate(r, 6 * U, 6 * U))) * 100 + p.Dots.Count(d => room.Contains(d));
                if (cost < least) { least = cost; best = r; }
            }
        if (!best.IsEmpty) dc.DrawText(t, best.TopLeft);
    }

    // ------------------------------------------------------------------ pies and donuts

    private static Point OnEllipse(Point c, double r, double degrees, double tilt) =>
        new(c.X + r * Math.Cos(degrees * Math.PI / 180), c.Y + r * Math.Sin(degrees * Math.PI / 180) * tilt);

    /// <summary>A slice from <paramref name="a0"/> to <paramref name="a1"/> degrees (clockwise from the right), with a hole of radius <paramref name="inner"/> for a donut, squashed by <paramref name="tilt"/>.</summary>
    private static Geometry Slice(Point c, double r, double inner, double a0, double a1, double tilt)
    {
        double sweep = a1 - a0;
        if (sweep >= 359.95)
        {
            var whole = new GeometryGroup { FillRule = FillRule.EvenOdd };
            whole.Children.Add(new EllipseGeometry(c, r, r * tilt));
            if (inner > 0) whole.Children.Add(new EllipseGeometry(c, inner, inner * tilt));
            whole.Freeze();
            return whole;
        }
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(inner > 0 ? OnEllipse(c, inner, a0, tilt) : c, true, true);
            ctx.LineTo(OnEllipse(c, r, a0, tilt), true, true);
            ctx.ArcTo(OnEllipse(c, r, a1, tilt), new Size(r, r * tilt), 0, sweep > 180, SweepDirection.Clockwise, true, true);
            if (inner > 0)
            {
                ctx.LineTo(OnEllipse(c, inner, a1, tilt), true, true);
                ctx.ArcTo(OnEllipse(c, inner, a0, tilt), new Size(inner, inner * tilt), 0, sweep > 180, SweepDirection.Counterclockwise, true, true);
            }
        }
        g.Freeze();
        return g;
    }

    /// <summary>The slices' angles (degrees, from the top, clockwise), each slice's share of the whole, and the total.</summary>
    private static (double[] From, double[] Sweep, double[] Share, double Total) Slices(ChartPaint p, double start)
    {
        var values = p.Figures.Series[0].Values.Select(v => Math.Max(0, v ?? 0)).ToArray();
        double total = values.Sum();
        var from = new double[values.Length];
        var sweep = new double[values.Length];
        var share = new double[values.Length];
        double a = start;
        for (int i = 0; i < values.Length; i++)
        {
            share[i] = total > 0 ? values[i] / total : 0;
            from[i] = a;
            sweep[i] = 360 * share[i];
            a += sweep[i];
        }
        return (from, sweep, share, total);
    }

    /// <summary>How far slice <paramref name="i"/> is pulled out: its callout's share.</summary>
    private static double Pulled(ChartPaint p, int i) => p.Calls.Where(x => x.Part == i).Select(x => x.Share).DefaultIfEmpty(0).Max();

    private void DrawPie(DrawingContext dc, ChartPaint p, Rect room)
    {
        var (from, sweep, share, total) = Slices(p, -90);
        if (total <= 0) return;
        bool donut = p.Chart.Type == ChartKind.Donut;
        double r = Math.Min(room.Height * 0.4, room.Width * 0.24);
        var centre = new Point(room.X + room.Width / 2, room.Y + room.Height / 2);
        double inner = donut ? r * 0.58 : 0;
        var gap = new Pen(new SolidColorBrush(p.Surface), 3 * U);
        for (int i = 0; i < from.Length; i++)
        {
            double grown = p.Grown(i);
            if (grown <= 0 || sweep[i] <= 0) continue;
            double mid = from[i] + sweep[i] / 2, pull = Pulled(p, i) * r * 0.09;
            var c = OnEllipse(centre, pull, mid, 1);
            var colour = p.Dim(p.Colours[i % p.Colours.Length], p.Strength(i, -1));
            dc.DrawGeometry(new SolidColorBrush(colour), gap, Slice(c, r, inner, from[i], from[i] + sweep[i] * grown, 1));
        }
        DrawSliceNames(dc, p, centre, r, 1, from, sweep, share, room);
        if (donut)
        {
            double shown = p.Poster ? 1 : Math.Clamp((p.Local - p.Times.BuildEnd) / 0.4, 0, 1);
            var big = Text(Charts.Format(total, p.Chart), 44 * U, p.Ink, Bold, inner * 1.7, 1);
            var name = Text(p.Figures.Series[0].Name, 26 * U, p.Muted, Regular, inner * 1.6, 1);
            dc.PushOpacity(shown);
            dc.DrawText(big, new Point(centre.X - big.Width / 2, centre.Y - (big.Height + name.Height) / 2));
            dc.DrawText(name, new Point(centre.X - name.Width / 2, centre.Y - (big.Height + name.Height) / 2 + big.Height));
            dc.Pop();
        }
    }

    /// <summary>Each slice's name and share beside it, outside the pie, with a short line to it; a callout''s value on its slice.</summary>
    private void DrawSliceNames(DrawingContext dc, ChartPaint p, Point centre, double r, double tilt, double[] from, double[] sweep, double[] share, Rect room, double drop = 0)
    {
        var tick = new Pen(p.Muted, 2 * U);
        for (int i = 0; i < from.Length; i++)
        {
            double grown = p.Grown(i);
            if (grown < 0.6 || sweep[i] <= 0) continue;
            double mid = from[i] + sweep[i] / 2, pull = Pulled(p, i) * r * 0.09;
            var c = OnEllipse(centre, pull, mid, tilt);
            var edge = OnEllipse(c, r * 1.02, mid, tilt);
            var outer = OnEllipse(c, r * 1.12, mid, tilt);
            if (Math.Sin(mid * Math.PI / 180) > 0) { edge.Y += drop; outer.Y += drop; }
            bool right = Math.Cos(mid * Math.PI / 180) >= 0;
            string percent = (share[i] * 100).ToString(share[i] < 0.1 ? "0.#" : "0", CultureInfo.InvariantCulture) + "%";
            string words = p.Chart.Values ? $"{p.Figures.Labels[i]}  {Charts.Format(p.Figures.Series[0].Values[i] ?? 0, p.Chart)}" : $"{p.Figures.Labels[i]}  {percent}";
            var t = Text(words, 28 * U, p.Ink, SemiBold, room.Width * 0.3, 1);
            dc.PushOpacity(Math.Clamp((grown - 0.6) / 0.4, 0, 1) * p.Strength(i, -1));
            dc.DrawLine(tick, edge, outer);
            var at = new Point(right ? outer.X + 8 * U : outer.X - 8 * U - t.Width, outer.Y - t.Height / 2);
            at.X = Math.Clamp(at.X, room.Left, Math.Max(room.Left, room.Right - t.Width));
            dc.DrawText(t, at);
            dc.Pop();
        }
        foreach (var call in p.Calls)
            if (call.Part < from.Length)
            {
                double mid = from[call.Part] + sweep[call.Part] / 2;
                var c = OnEllipse(centre, call.Share * r * 0.09, mid, tilt);
                var at = OnEllipse(c, r * 0.62, mid, tilt);
                DrawChartCallout(dc, CalloutWords(p, call.Callout, p.Figures.Series[0].Values[call.Part] ?? 0), at,
                    p.Colours[call.Part % p.Colours.Length], call.Share * p.Grown(call.Part), room);
            }
    }

    /// <summary>A pie in depth: a tilted disc with thickness, the front of its edge in a darker shade, the camera moving round it.</summary>
    private void DrawPieDeep(DrawingContext dc, ChartPaint p, Rect room)
    {
        bool donut = p.Chart.Type == ChartKind.Donut;
        double tilt = 0.5;
        double r = Math.Min(room.Height * 0.78 / (2 * tilt + 0.2), room.Width * 0.25), thick = r * 0.2;
        double turn = p.Chart.Turn && !p.Poster ? 40 * VideoPlan.Ease(Math.Clamp(p.Local / Math.Max(1, p.Length), 0, 1)) : 0;
        var (from, sweep, share, total) = Slices(p, -90 + turn);
        if (total <= 0) return;
        var centre = new Point(room.X + room.Width / 2, room.Y + room.Height / 2 - thick / 2);
        double inner = donut ? r * 0.58 : 0;
        var gap = new Pen(new SolidColorBrush(p.Surface), 2.5 * U);
        // The walls: for each slice, its outer edge where it faces the viewer (the front half), and for a donut the
        // inner edge where it shows through the hole (the back half); then the tops over them.
        void Wall(int i, double radius, bool front)
        {
            double grown = p.Grown(i);
            if (grown <= 0) return;
            double a0 = from[i], a1 = from[i] + sweep[i] * grown, mid = from[i] + sweep[i] / 2;
            var c = OnEllipse(centre, Pulled(p, i) * r * 0.09, mid, tilt);
            var colour = p.Dim(Mix(p.Colours[i % p.Colours.Length], Colors.Black, 0.35), p.Strength(i, -1));
            // The part of the edge facing the viewer: sin(a) > 0 at the front, < 0 at the back.
            var span = new List<Point>();
            void Flush()
            {
                if (span.Count < 2) { span.Clear(); return; }
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(span[0], true, true);
                    foreach (var pt in span.Skip(1)) ctx.LineTo(pt, true, true);
                    for (int k = span.Count - 1; k >= 0; k--) ctx.LineTo(new Point(span[k].X, span[k].Y + thick), true, true);
                }
                g.Freeze();
                dc.DrawGeometry(new SolidColorBrush(colour), null, g);
                span.Clear();
            }
            for (double a = a0; a <= a1 + 0.001; a += Math.Min(2, Math.Max(0.25, a1 - a0)))
            {
                double at = Math.Min(a, a1);
                bool faces = front ? Math.Sin(at * Math.PI / 180) > -0.02 : Math.Sin(at * Math.PI / 180) < 0.02;
                if (faces) span.Add(OnEllipse(c, radius, at, tilt));
                else Flush();
                if (at >= a1) break;
            }
            Flush();
        }
        if (donut) for (int i = 0; i < from.Length; i++) Wall(i, inner, front: false);
        // Slices further back first, so a pulled-out slice in front covers the walls behind it.
        foreach (int i in Enumerable.Range(0, from.Length).OrderBy(i => Math.Sin((from[i] + sweep[i] / 2) * Math.PI / 180)))
            Wall(i, r, front: true);
        for (int i = 0; i < from.Length; i++)
        {
            double grown = p.Grown(i);
            if (grown <= 0 || sweep[i] <= 0) continue;
            double mid = from[i] + sweep[i] / 2;
            var c = OnEllipse(centre, Pulled(p, i) * r * 0.09, mid, tilt);
            var colour = p.Dim(p.Colours[i % p.Colours.Length], p.Strength(i, -1));
            dc.DrawGeometry(new SolidColorBrush(colour), gap, Slice(c, r, inner, from[i], from[i] + sweep[i] * grown, tilt));
        }
        DrawSliceNames(dc, p, centre, r, tilt, from, sweep, share, room, thick);
    }

    // ------------------------------------------------------------------ scatters

    private void DrawScatter(DrawingContext dc, ChartPaint p, Rect room)
    {
        var c = p.Chart;
        var f = p.Figures;
        var all = f.Series.SelectMany(s => s.Points).ToList();
        if (all.Count == 0) return;
        var (x0, x1, xs) = Charts.Axis(all.Min(q => q.X), all.Max(q => q.X), false, 6);
        var (y0, y1, ys) = Charts.Axis(all.Min(q => q.Y), all.Max(q => q.Y), false, 5, c.Min, c.Max);
        double legend = DrawLegend(dc, p, room);
        room = new Rect(room.X, room.Y + legend, room.Width, Math.Max(40 * U, room.Height - legend));
        var yTicks = new List<double>();
        for (double v = y0; v <= y1 + ys * 1e-6; v += ys) yTicks.Add(Math.Round(v, 9));
        var xTicks = new List<double>();
        for (double v = x0; v <= x1 + xs * 1e-6; v += xs) xTicks.Add(Math.Round(v, 9));
        var axisChart = new Chart();
        var yTexts = yTicks.Select(v => Text(Charts.Format(v, c, true), 26 * U, p.Muted, Regular, 400 * U, 1)).ToList();
        var xTexts = xTicks.Select(v => Text(Charts.Format(v, axisChart, true), 26 * U, p.Muted, Regular, 400 * U, 1)).ToList();
        var yTitle = c.YTitle is { Length: > 0 } yt ? Text(yt, 26 * U, p.Muted, SemiBold, room.Height * 0.8, 1) : null;
        var xTitle = c.XTitle is { Length: > 0 } xt ? Text(xt, 26 * U, p.Muted, SemiBold, room.Width * 0.8, 1) : null;
        double left = room.X + (yTitle is null ? 0 : yTitle.Height + 16 * U) + yTexts.Max(t => t.Width) + 16 * U;
        double bottom = room.Bottom - xTexts.Max(t => t.Height) - 12 * U - (xTitle is null ? 0 : xTitle.Height + 12 * U);
        var plot = new Rect(left, room.Y + 12 * U, Math.Max(10, room.Right - 40 * U - left), Math.Max(10, bottom - room.Y - 12 * U));
        double X(double v) => plot.Left + (v - x0) / (x1 - x0) * plot.Width;
        double Y(double v) => plot.Bottom - (v - y0) / (y1 - y0) * plot.Height;
        for (int k = 0; k < yTicks.Count; k++)
        {
            dc.DrawLine(k == 0 ? p.Base : p.Grid, new Point(plot.Left, Y(yTicks[k])), new Point(plot.Right, Y(yTicks[k])));
            dc.DrawText(yTexts[k], new Point(plot.Left - 14 * U - yTexts[k].Width, Y(yTicks[k]) - yTexts[k].Height / 2));
        }
        for (int k = 0; k < xTicks.Count; k++)
        {
            dc.DrawLine(k == 0 ? p.Base : p.Grid, new Point(X(xTicks[k]), plot.Top), new Point(X(xTicks[k]), plot.Bottom));
            dc.DrawText(xTexts[k], new Point(X(xTicks[k]) - xTexts[k].Width / 2, plot.Bottom + 10 * U));
        }
        if (yTitle is not null)
        {
            dc.PushTransform(new RotateTransform(-90, room.X, plot.Top + plot.Height / 2));
            dc.DrawText(yTitle, new Point(room.X - yTitle.Width / 2, plot.Top + plot.Height / 2));
            dc.Pop();
        }
        if (xTitle is not null) dc.DrawText(xTitle, new Point(plot.Left + (plot.Width - xTitle.Width) / 2, room.Bottom - xTitle.Height));
        var ring = new SolidColorBrush(p.Surface);
        double r = all.Count > 300 ? 5 * U : 7 * U;
        for (int j = 0; j < f.Series.Count; j++)
            for (int k = 0; k < f.Series[j].Points.Count; k++)
            {
                double grown = p.Grown(k);
                if (grown <= 0) continue;
                var q = f.Series[j].Points[k];
                var at = new Point(X(q.X), Y(q.Y));
                p.Dots.Add(at);
                double size = r * (0.4 + 0.6 * grown);
                dc.DrawEllipse(ring, null, at, size + 2.5 * U, size + 2.5 * U);
                dc.DrawEllipse(new SolidColorBrush(p.Dim(p.Colours[j % p.Colours.Length], p.Strength(k, j))), null, at, size, size);
            }
        if (c.Trend && p.Trend > 0 && Charts.Fit(f.Series[0].Points.Select(q => (q.X, q.Y)).ToList()) is { } fit)
            DrawTrend(dc, p, new Point(X(x0), Y(fit.Intercept + fit.Slope * x0)), new Point(X(x1), Y(fit.Intercept + fit.Slope * x1)), plot);
        foreach (var call in p.Calls)
            if (call.Series < f.Series.Count && call.Part < f.Series[call.Series].Points.Count)
            {
                var q = f.Series[call.Series].Points[call.Part];
                string words = call.Callout.Text is { Length: > 0 } own ? own
                    : call.Part < f.Labels.Count ? $"{f.Labels[call.Part]}: {Charts.Format(q.Y, c)}" : CalloutWords(p, call.Callout, q.Y, q.X);
                DrawChartCallout(dc, words, new Point(X(q.X), Y(q.Y) - r), p.Colours[call.Series % p.Colours.Length], call.Share * p.Grown(call.Part), room);
            }
    }

    // ------------------------------------------------------------------ in depth

    /// <summary>A view of a chart in depth: turned <paramref name="yaw"/> degrees round the upright, looked at from <paramref name="pitch"/> degrees above.</summary>
    private readonly record struct DeepView(double Yaw, double Pitch, double Scale, double X, double Y)
    {
        public Point At(double x, double y, double z)
        {
            double a = Yaw * Math.PI / 180, b = Pitch * Math.PI / 180;
            double sx = x * Math.Cos(a) + z * Math.Sin(a), depth = -x * Math.Sin(a) + z * Math.Cos(a);
            return new Point(X + sx * Scale, Y - (y * Math.Cos(b) + depth * Math.Sin(b)) * Scale);
        }

        /// <summary>How far away a point is: the larger, the further (drawn first).</summary>
        public double Far(double x, double y, double z)
        {
            double a = Yaw * Math.PI / 180, b = Pitch * Math.PI / 180;
            return (-x * Math.Sin(a) + z * Math.Cos(a)) * Math.Cos(b) - y * Math.Sin(b);
        }

        /// <summary>The view fitted into <paramref name="room"/>: the corners of the space at both ends of the turn inside it.</summary>
        public static DeepView Fit(Rect room, double yaw, double pitch, IEnumerable<double> yaws, (double X, double Y, double Z) lo, (double X, double Y, double Z) hi)
        {
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            foreach (double turn in yaws)
            {
                var unit = new DeepView(turn, pitch, 1, 0, 0);
                foreach (var x in new[] { lo.X, hi.X })
                    foreach (var y in new[] { lo.Y, hi.Y })
                        foreach (var z in new[] { lo.Z, hi.Z })
                        {
                            var pt = unit.At(x, y, z);
                            minX = Math.Min(minX, pt.X); maxX = Math.Max(maxX, pt.X); minY = Math.Min(minY, pt.Y); maxY = Math.Max(maxY, pt.Y);
                        }
            }
            double scale = Math.Min(room.Width / Math.Max(1e-6, maxX - minX), room.Height / Math.Max(1e-6, maxY - minY));
            return new DeepView(yaw, pitch, scale, room.X + (room.Width - (maxX - minX) * scale) / 2 - minX * scale, room.Y + (room.Height - (maxY - minY) * scale) / 2 - minY * scale);
        }
    }

    private static Geometry Polygon(params Point[] points)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(points[0], true, true);
            foreach (var pt in points.Skip(1)) ctx.LineTo(pt, true, true);
        }
        g.Freeze();
        return g;
    }

    /// <summary>Columns in depth: boxes standing on a floor grid, a row for each series (or stacked), with value lines on the walls behind them.</summary>
    private void DrawColumnsDeep(DrawingContext dc, ChartPaint p, Rect room)
    {
        var c = p.Chart;
        var f = p.Figures;
        int n = f.Labels.Count, m = f.Series.Count;
        if (n == 0) return;
        bool stacked = c.Stacked;
        int rows = stacked ? 1 : m;
        double hi = 0;
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int j = 0; j < m; j++) if (i < f.Series[j].Values.Count && f.Series[j].Values[i] is { } v) { if (stacked) sum += Math.Max(0, v); else hi = Math.Max(hi, v); }
            hi = Math.Max(hi, sum);
        }
        var (_, max, step) = Charts.Axis(0, hi, true, 5, null, c.Max);
        double height = Math.Max(2.2, n * 0.42);
        double H(double v) => v / max * height;
        double legend = stacked || m < 2 ? DrawLegend(dc, p, room) : 0;
        room = new Rect(room.X, room.Y + legend, room.Width, Math.Max(40 * U, room.Height - legend));
        var inner = new Rect(room.X + 90 * U, room.Y + 10 * U, Math.Max(10, room.Width - 90 * U - (stacked || m < 2 ? 40 * U : 220 * U)), Math.Max(10, room.Height - 70 * U));
        double turn = c.Turn && !p.Poster ? VideoPlan.Ease(Math.Clamp(p.Local / Math.Max(1, p.Length), 0, 1)) : 0.5;
        double yaw = 22 + 16 * turn, pitch = stacked || m < 2 ? 24 : 32;
        var view = DeepView.Fit(inner, yaw, pitch, new[] { 22.0, 38.0 }, (0, 0, 0), (n, height, rows));

        // The floor and the two walls at the back, with lines at the round values.
        var floorBrush = new SolidColorBrush(Color.FromArgb(0x18, 0x94, 0xA3, 0xB8));
        dc.DrawGeometry(floorBrush, null, Polygon(view.At(0, 0, 0), view.At(n, 0, 0), view.At(n, 0, rows), view.At(0, 0, rows)));
        for (int i = 0; i <= n; i++) dc.DrawLine(p.Grid, view.At(i, 0, 0), view.At(i, 0, rows));
        for (int j = 0; j <= rows; j++) dc.DrawLine(p.Grid, view.At(0, 0, j), view.At(n, 0, j));
        for (double v = 0; v <= max + step * 1e-6; v += step)
        {
            double y = H(v);
            var pen = v == 0 ? p.Base : p.Grid;
            dc.DrawLine(pen, view.At(0, y, rows), view.At(n, y, rows));
            dc.DrawLine(pen, view.At(0, y, 0), view.At(0, y, rows));
            var t = Text(Charts.Format(v, c, true), 26 * U, p.Muted, Regular, 300 * U, 1);
            var at = view.At(0, y, 0);
            dc.DrawText(t, new Point(at.X - 14 * U - t.Width, at.Y - t.Height / 2));
        }
        dc.DrawLine(p.Base, view.At(0, 0, rows), view.At(0, height, rows));

        // The boxes, those further away first.
        var boxes = new List<(int I, int J, double X0, double X1, double Z0, double Z1, double Y0, double Y1, double V)>();
        for (int i = 0; i < n; i++)
        {
            double grown = p.Grown(i), below = 0;
            for (int j = 0; j < m; j++)
            {
                if (i >= f.Series[j].Values.Count || f.Series[j].Values[i] is not { } v) continue;
                double z = stacked ? 0 : j;
                double y0 = stacked ? below : 0, y1 = stacked ? below + Math.Max(0, v) : Math.Max(0, v);
                if (stacked) below = y1;
                boxes.Add((i, j, i + 0.2, i + 0.8, z + 0.2, z + 0.8, H(y0) * grown, H(y1) * grown, v));
            }
        }
        var surface = new Pen(new SolidColorBrush(Color.FromArgb(0x50, p.Surface.R, p.Surface.G, p.Surface.B)), 1.2 * U);
        foreach (var b in boxes.OrderByDescending(b => view.Far((b.X0 + b.X1) / 2, (b.Y0 + b.Y1) / 2, (b.Z0 + b.Z1) / 2)))
        {
            if (b.Y1 - b.Y0 < 1e-4) continue;
            var colour = p.Colours[b.J % p.Colours.Length];
            double strength = p.Strength(b.I, b.J);
            Brush Shade(double toward, Color with) => new SolidColorBrush(p.Dim(Mix(colour, with, toward), strength));
            // Seen from the front, a little from the right and from above: the right side, the front, then the top.
            dc.DrawGeometry(Shade(0.35, Colors.Black), surface, Polygon(view.At(b.X1, b.Y0, b.Z0), view.At(b.X1, b.Y0, b.Z1), view.At(b.X1, b.Y1, b.Z1), view.At(b.X1, b.Y1, b.Z0)));
            dc.DrawGeometry(Shade(0.12, Colors.Black), surface, Polygon(view.At(b.X0, b.Y0, b.Z0), view.At(b.X1, b.Y0, b.Z0), view.At(b.X1, b.Y1, b.Z0), view.At(b.X0, b.Y1, b.Z0)));
            dc.DrawGeometry(Shade(0.22, Colors.White), surface, Polygon(view.At(b.X0, b.Y1, b.Z0), view.At(b.X1, b.Y1, b.Z0), view.At(b.X1, b.Y1, b.Z1), view.At(b.X0, b.Y1, b.Z1)));
        }

        // The labels along the front edge, and the series' names along the right side.
        for (int i = 0; i < n; i++)
        {
            var t = Text(f.Labels[i], 26 * U, p.Muted, Regular, Math.Max(60 * U, view.Scale * 1.1), 1);
            var at = view.At(i + 0.5, 0, 0);
            dc.DrawText(t, new Point(at.X - t.Width / 2, at.Y + 10 * U));
        }
        if (!stacked && m >= 2)
            for (int j = 0; j < m; j++)
            {
                var t = Text(f.Series[j].Name, 26 * U, p.Ink, SemiBold, 200 * U, 1);
                var at = view.At(n, 0, j + 0.5);
                dc.DrawRoundedRectangle(new SolidColorBrush(p.Colours[j % p.Colours.Length]), null, new Rect(at.X + 14 * U, at.Y - 7 * U, 14 * U, 14 * U), 3 * U, 3 * U);
                dc.DrawText(t, new Point(at.X + 36 * U, at.Y - t.Height / 2));
            }
        foreach (var b in boxes)
        {
            if (c.Values && p.Grown(b.I) >= 0.98 && !p.Calls.Any(x => x.Part == b.I && x.Series == b.J))
            {
                var t = Text(Charts.Format(b.V, c), 24 * U, p.Ink, SemiBold, 200 * U, 1);
                var top = view.At((b.X0 + b.X1) / 2, b.Y1, (b.Z0 + b.Z1) / 2);
                dc.DrawText(t, new Point(top.X - t.Width / 2, top.Y - t.Height - 6 * U));
            }
        }
        foreach (var call in p.Calls)
            if (boxes.Where(b => b.I == call.Part && b.J == call.Series).Select(b => ((double, double, double, double)?)((b.X0 + b.X1) / 2, b.Y1, (b.Z0 + b.Z1) / 2, b.V)).FirstOrDefault() is { } top)
                DrawChartCallout(dc, CalloutWords(p, call.Callout, top.Item4), view.At(top.Item1, top.Item2, top.Item3), p.Colours[call.Series % p.Colours.Length], call.Share * p.Grown(call.Part), room);
    }

    /// <summary>A scatter in depth: points in a box with a floor grid, turning slowly so their depth is seen.</summary>
    private void DrawScatterDeep(DrawingContext dc, ChartPaint p, Rect room)
    {
        var c = p.Chart;
        var f = p.Figures;
        var all = f.Series.SelectMany(s => s.Points).ToList();
        if (all.Count == 0) return;
        var axisChart = new Chart();
        var (x0, x1, _) = Charts.Axis(all.Min(q => q.X), all.Max(q => q.X), false, 4);
        var (y0, y1, _) = Charts.Axis(all.Min(q => q.Y), all.Max(q => q.Y), false, 4, c.Min, c.Max);
        var (z0, z1, _) = Charts.Axis(all.Min(q => q.Z), all.Max(q => q.Z), false, 4);
        double N(double v, double lo, double hi) => (v - lo) / Math.Max(1e-9, hi - lo) * 2 - 1;
        double legend = DrawLegend(dc, p, room);
        room = new Rect(room.X, room.Y + legend, room.Width, Math.Max(40 * U, room.Height - legend));
        var inner = new Rect(room.X + 80 * U, room.Y + 20 * U, Math.Max(10, room.Width - 160 * U), Math.Max(10, room.Height - 80 * U));
        // The box turns steadily through the scene, so the depth of each point is seen.
        double turn = c.Turn && !p.Poster ? Math.Clamp(p.Local / Math.Max(1, p.Length), 0, 1) : 0.5;
        double yaw = 20 + 50 * turn, pitch = 20;
        var yaws = Enumerable.Range(0, 11).Select(k => 20 + 5.0 * k);
        var view = DeepView.Fit(inner, yaw, pitch, yaws, (-1, -1, -1), (1, 1, 1));
        // The floor grid and the edges of the box.
        for (int k = 0; k <= 4; k++)
        {
            double t = -1 + k * 0.5;
            dc.DrawLine(p.Grid, view.At(t, -1, -1), view.At(t, -1, 1));
            dc.DrawLine(p.Grid, view.At(-1, -1, t), view.At(1, -1, t));
        }
        var corners = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) };
        foreach (var (x, z) in corners) dc.DrawLine(p.Grid, view.At(x, -1, z), view.At(x, 1, z));
        for (int k = 0; k < 4; k++)
        {
            var (ax, az) = corners[k];
            var (bx, bz) = corners[(k + 1) % 4];
            dc.DrawLine(p.Base, view.At(ax, -1, az), view.At(bx, -1, bz));
            dc.DrawLine(p.Grid, view.At(ax, 1, az), view.At(bx, 1, bz));
        }
        // The measures along the three front edges: their names at the middle, their values at the ends. As the box
        // turns between 20° and 70°, the corner at x = 1, z = -1 stays nearest and the edge x = -1, z = -1 leftmost.
        void Under(string words, Point at, double down = 0, FontWeight? weight = null)
        {
            var t = Text(words, 24 * U, p.Muted, weight == FontWeights.SemiBold ? SemiBold : Regular, 300 * U, 1);
            dc.DrawText(t, new Point(at.X - t.Width / 2, at.Y + 8 * U + down));
        }
        void Beside(string words, Point at, bool left, bool above = false, bool named = false)
        {
            var t = Text(words, 24 * U, p.Muted, named ? SemiBold : Regular, 300 * U, 1);
            dc.DrawText(t, new Point(left ? at.X - 14 * U - t.Width : at.X + 14 * U, above ? at.Y - t.Height : at.Y - t.Height / 2));
        }
        Under(Charts.Format(x0, axisChart, true), view.At(-1, -1, -1));
        Under(Charts.Format(x1, axisChart, true), view.At(1, -1, -1));
        if (c.XTitle is { Length: > 0 } xt) Under(xt, view.At(0, -1, -1), 30 * U, FontWeights.SemiBold);
        Beside(Charts.Format(y0, c, true), view.At(-1, -1, -1), left: true, above: true);
        Beside(Charts.Format(y1, c, true), view.At(-1, 1, -1), left: true);
        if (c.YTitle is { Length: > 0 } yt) Beside(yt, view.At(-1, 0, -1), left: true, named: true);
        Beside(Charts.Format(z1, axisChart, true), view.At(1, -1, 1), left: false);
        if (c.ZTitle is { Length: > 0 } zt) Beside(zt, view.At(1, -1, 0), left: false, named: true);
        var dots = new List<(int J, int K, Point At, Point Floor, double Far)>();
        for (int j = 0; j < f.Series.Count; j++)
            for (int k = 0; k < f.Series[j].Points.Count; k++)
            {
                var q = f.Series[j].Points[k];
                double x = N(q.X, x0, x1), y = N(q.Y, y0, y1), z = N(q.Z, z0, z1);
                dots.Add((j, k, view.At(x, y, z), view.At(x, -1, z), view.Far(x, y, z)));
            }
        double nearest = dots.Min(d => d.Far), furthest = dots.Max(d => d.Far);
        var ring = new SolidColorBrush(p.Surface);
        foreach (var (j, k, at, floor, far) in dots.OrderByDescending(d => d.Far))
        {
            double grown = p.Grown(k);
            if (grown <= 0) continue;
            // Nearer points a little larger, so the depth reads; a line down to the floor and a shadow there show where it stands.
            double near = 1 - (far - nearest) / Math.Max(1e-9, furthest - nearest);
            double r = 7 * U * (0.85 + 0.4 * near) * (0.4 + 0.6 * grown);
            var colour = p.Dim(p.Colours[j % p.Colours.Length], p.Strength(k, j));
            var stem = new SolidColorBrush(p.Dim(colour, 0.45 * grown));
            dc.DrawLine(new Pen(stem, 1.5 * U), at, floor);
            dc.DrawEllipse(stem, null, floor, r * 0.8, r * 0.8 * Math.Sin(pitch * Math.PI / 180) * 1.4);
            dc.DrawEllipse(ring, null, at, r + 2.5 * U, r + 2.5 * U);
            dc.DrawEllipse(new SolidColorBrush(colour), null, at, r, r);
        }
        foreach (var call in p.Calls)
            if (dots.Any(d => d.J == call.Series && d.K == call.Part) && dots.First(d => d.J == call.Series && d.K == call.Part) is { At: var at })
            {
                var q = f.Series[call.Series].Points[call.Part];
                string words = call.Callout.Text is { Length: > 0 } own ? own : call.Part < f.Labels.Count ? f.Labels[call.Part] : CalloutWords(p, call.Callout, q.Y, q.X);
                DrawChartCallout(dc, words, at, p.Colours[call.Series % p.Colours.Length], call.Share * p.Grown(call.Part), room);
            }
    }
}

using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

// The filter of a console: a bar under its title in which words are typed, and a mark round them in the lines that have them.
public sealed partial class CompositionRenderer
{
    // Tags that keep laid-out text apart from the console's own lines in the same words.
    private static readonly HashSet<string> FoldDark = new(), FoldLight = new(), FilterDark = new(), FilterLight = new();

    /// <summary>The ink of "… 40 lines": quieter than what the program printed, and still easy to read.</summary>
    private static Color FoldInk(bool light) => light ? Color.FromRgb(0x5A, 0x62, 0x6C) : Color.FromRgb(0x9D, 0xA5, 0xB1);

    /// <summary>A line that stands for others that are folded away.</summary>
    private double DrawFoldLine(DrawingContext dc, string text, Point at, double size, bool light) =>
        DrawLaid(dc, Laid((text, size, false, light ? FoldLight : FoldDark), () => [(TerminalText(text, size, FoldInk(light)), 0)]), at);

    /// <summary>The words a filter looks for, marked in a line that has them.</summary>
    /// <param name="line">All of the line, which can go on in the next one of the window: the mark goes on there too.</param>
    /// <param name="from">Where the part drawn at <paramref name="at"/> begins in it.</param>
    private void DrawFound(DrawingContext dc, TerminalFilter filter, string line, int from, int length, Point at, double size, double charW, double shown, bool light)
    {
        foreach (var (place, wide) in filter.Places(line))
        {
            int a = Math.Max(place, from), b = Math.Min(place + wide, from + length);
            if (b <= a) continue;
            var box = new Rect(at.X + (a - from) * charW - 2 * U, at.Y - size * 0.06, (b - a) * charW + 4 * U, size * 1.32);
            var tint = light ? Color.FromArgb((byte)(0xE0 * shown), 0xFF, 0xE9, 0x8A) : Color.FromArgb((byte)(0x58 * shown), Amber.R, Amber.G, Amber.B);
            var edge = light ? Color.FromArgb((byte)(255 * shown), 0xB4, 0x83, 0x09) : Color.FromArgb((byte)(255 * shown), Amber.R, Amber.G, Amber.B);
            dc.DrawRoundedRectangle(new SolidColorBrush(tint), new Pen(new SolidColorBrush(edge), 1.6 * U), box, 4 * U, 4 * U);
        }
    }

    /// <summary>The bar a filter is typed in: its sign, the words so far, and how many lines have them.</summary>
    private void DrawFilterBar(DrawingContext dc, Rect bar, FilterNow now, double local, double size, double charW, bool light)
    {
        var back = light ? Color.FromRgb(0xE3, 0xE7, 0xEC) : Color.FromRgb(0x24, 0x2A, 0x33);
        var ink = light ? Color.FromRgb(0x1F, 0x23, 0x28) : Color.FromRgb(0xF1, 0xF3, 0xF6);
        dc.DrawRectangle(new SolidColorBrush(back), null, bar);
        dc.DrawRectangle(new SolidColorBrush(light ? Color.FromRgb(0xB9, 0xC1, 0xCB) : Color.FromRgb(0x45, 0x4F, 0x5E)), null, new Rect(bar.X, bar.Bottom - 1.6 * U, bar.Width, 1.6 * U));
        double middle = bar.Y + bar.Height / 2, side = size * 1.05, x = bar.X + 22 * U;
        if (IconShape("filter") is { } sign)
        {
            var shape = sign.Clone();
            var place = new TransformGroup();
            place.Children.Add(new ScaleTransform(side / 24, side / 24));
            place.Children.Add(new TranslateTransform(x, middle - side / 2));
            shape.Transform = place;
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(light ? Color.FromRgb(0x8A, 0x5A, 0x00) : Amber), 2.2 * U) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, shape);
        }
        x += side + 14 * U;
        var count = Text(now.Count, size * 0.86, new SolidColorBrush(ink), Regular, bar.Width * 0.5, 1);
        double countX = bar.Right - 22 * U - count.Width;
        Put(dc, count, new Point(countX, middle - count.Height / 2));
        // A long filter leaves its beginning out, as a box that is typed in does.
        int fits = Math.Max(4, (int)((countX - x - 30 * U) / charW));
        string typed = now.Typed.Length > fits ? now.Typed[^fits..] : now.Typed;
        if (typed.Length > 0) x = DrawLaid(dc, Laid((typed, size, false, light ? FilterLight : FilterDark), () => [(TerminalText(typed, size, ink), 0)]), new Point(x, middle - size * 0.6));
        if (now.Typing && (int)(local * 2.5) % 2 == 0) dc.DrawRectangle(new SolidColorBrush(ink), null, new Rect(x + 1 * U, middle - size * 0.58, 2.4 * U, size * 1.16));
    }
}

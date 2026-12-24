using System.Globalization;

namespace ClickTrail.Core.Video;

public sealed partial class HistoryFamily
{
    /// <summary>
    /// A window with lines of a file: their numbers as the file has them, a sign for what was added or taken out, and tints
    /// behind them. The conflict, the versions of a file and the change of a pull request are all shown with it.
    /// </summary>
    private sealed class Listing
    {
        private readonly FigureSheet _sheet;
        private readonly string? _language;
        private readonly double _x, _w, _numberRight, _numberWide;
        /// <summary>What the lines are cut off by: the whole window, or the part with its rows.</summary>
        private readonly Figure _on;

        /// <param name="rows">The most lines it has to show at once; <paramref name="longest"/> are the letters of the longest.</param>
        /// <param name="before">How many letters wide what stands in front of the lines is (see <see cref="Before"/>).</param>
        /// <param name="scrolls">There are more lines than rows: those over and under them are not seen.</param>
        public Listing(FigureSheet sheet, double left, double top, double w, double h, string? language, string title, double size, int rows, int longest, double before, bool signs, bool scrolls = false)
        {
            (_sheet, _language, _x, _w) = (sheet, language, left, w);
            Panel = sheet.CodeWindow(left, top, w, h, Array.Empty<string>(), language, title, size, false, rows, (int)Math.Ceiling(longest + before));
            Left = Panel.Left + before * Panel.Letter;
            _numberRight = Left - Size * (signs ? 1.25 : 0.8);
            _numberWide = _numberRight - Panel.Left + 6;
            _on = Window;
            if (!scrolls) return;
            _on = sheet.Area(left, Y(0) - High / 2 - 1, w, rows * High + 2, "", "none", "none").On(Window);
            (_on.Clips, _on.Corner, _on.Name) = (true, 0, "rows");
        }

        public CodePanel Panel { get; }
        public Figure Window => Panel.Window;
        /// <summary>Where the lines start.</summary>
        public double Left { get; }
        public double Size => Panel.Size;
        public double High => Panel.LineHeight;
        public double Y(int row) => Panel.Y(row);

        /// <summary>How many letters wide the numbers (up to the last one) and the signs are.</summary>
        public static double Before(int last, bool signs) => last.ToString(CultureInfo.InvariantCulture).Length * 0.86 + (signs ? 2.4 : 1.6);

        /// <summary>The largest size, at most this one, with which the longest line goes into a window so wide.</summary>
        public static double Fit(double w, double size, int longest, double before) => Math.Min(size, (w - 40) / (Math.Ceiling(longest + before) * FigureKit.CodeLetter));

        public Figure Line(int row, string text, string name)
        {
            var f = _sheet.Code(Left, Y(row), _x + _w - 12 - Left, text, _language, Size).On(_on);
            (f.Ink, f.Layer, f.H, f.Name) = ("#E2E8F0", 2, High, name);
            return f;
        }

        public Figure Number(int row, int? number)
        {
            // Smaller than the lines, but still to be read where those are small themselves.
            var f = _sheet.Label(_numberRight, Y(row), _numberWide, number?.ToString(CultureInfo.InvariantCulture) ?? "", Math.Max(Size * 0.82, Math.Min(Size, 17)), "#A9B6C8", "right", "code").On(_on);
            (f.Layer, f.Name) = (2, $"number {row + 1}");
            return f;
        }

        /// <summary>+ in front of a line that was added, − in front of one that was taken out.</summary>
        public Figure Sign(int row, bool added, string name)
        {
            var f = _sheet.Label(Left - Size * 0.58, Y(row), Size * 0.7, added ? "+" : "−", Size, added ? "#4ADE80" : "#FA8080", "center", "code").On(_on);
            (f.Layer, f.Name) = (2, name);
            return f;
        }

        /// <summary>A colour behind lines, over the whole width.</summary>
        public Figure Tint(int row, double many, string colour, double strength, string name)
        {
            var f = _sheet.Area(_x, Y(row) - High / 2, _w, many * High, "", colour, "none").On(_on);
            (f.Corner, f.Opacity, f.Layer, f.Name) = (0, strength, 1, name);
            return f;
        }
    }
}

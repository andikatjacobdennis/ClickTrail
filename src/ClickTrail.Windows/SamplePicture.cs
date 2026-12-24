using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClickTrail.Windows;

/// <summary>
/// A picture drawn by the program to try looks and effects on: a lake in the evening, with a low sun, hills, a red house, a
/// yellow boat, dark trees and a pale sky. It has every colour, bright and dark parts, fine lines and soft ones.
/// </summary>
internal static class SamplePicture
{
    /// <summary>Where the sun stands, as shares of the width and the height.</summary>
    public const double SunX = 0.7, SunY = 0.27;

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static Brush Solid(string hex, double opacity = 1) { var b = new SolidColorBrush(C(hex)) { Opacity = opacity }; b.Freeze(); return b; }

    private static Brush Down(params (string Colour, double At)[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (colour, at) in stops) b.GradientStops.Add(new GradientStop(C(colour), at));
        b.Freeze();
        return b;
    }

    /// <summary>The picture; made on a thread that can draw (see <see cref="ThumbnailMaker.OnSta{T}"/>).</summary>
    public static BitmapSource Lake(int width, int height)
    {
        double w = width, h = height, shore = h * 0.56;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Down(("#23407A", 0), ("#5F7FB8", 0.35), ("#E9B48C", 0.8), ("#FFDDA8", 1)), null, new Rect(0, 0, w, shore));
            var sun = new Point(w * SunX, h * SunY);
            foreach (var (size, light) in new[] { (0.34, 0.35), (0.16, 0.5), (0.07, 0.8) })
            {
                var glow = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb((byte)(255 * light), 255, 232, 180), 0), new GradientStop(Color.FromArgb(0, 255, 215, 150), 1) } };
                glow.Freeze();
                dc.DrawEllipse(glow, null, sun, h * size, h * size);
            }
            dc.DrawEllipse(Solid("#FFFDF2"), null, sun, h * 0.032, h * 0.032);
            // Thin clouds, lit from below.
            var random = new Random(4);
            for (int i = 0; i < 9; i++)
            {
                double x = w * random.NextDouble(), y = h * (0.06 + 0.3 * random.NextDouble()), wide = w * (0.08 + 0.14 * random.NextDouble());
                for (int k = 0; k < 4; k++)
                    dc.DrawEllipse(Solid(k == 0 ? "#FFE3C4" : "#C9CBE0", 0.16), null, new Point(x + wide * (random.NextDouble() - 0.5), y - h * 0.006 * k), wide * (0.4 + 0.3 * random.NextDouble()), h * 0.008);
            }
            Hills(dc, w, shore, h * 0.17, "#8E9CC4", "#B9A9B8", 11);
            Hills(dc, w, shore, h * 0.11, "#5C6F9E", "#7F86A8", 23);
            Hills(dc, w, shore, h * 0.05, "#35507A", "#46618A", 37);
            // The lake: the sky upside down, broken into ripples, with the sun's path on it.
            dc.DrawRectangle(Down(("#E9BE98", 0), ("#7C8DB4", 0.3), ("#2C4A7C", 0.75), ("#1B3158", 1)), null, new Rect(0, shore, w, h - shore));
            for (int i = 0; i < 260; i++)
            {
                double depth = Math.Pow(random.NextDouble(), 1.3), y = shore + (h * 0.94 - shore) * depth, wide = w * (0.012 + 0.05 * depth) * (0.5 + random.NextDouble());
                bool path = i % 2 == 0;
                double x = path ? sun.X + w * (0.012 + 0.07 * depth) * (random.NextDouble() + random.NextDouble() - 1) : w * random.NextDouble();
                dc.DrawEllipse(path ? Solid("#FFEFC8", 0.75) : Solid(random.Next(2) == 0 ? "#AFC0E0" : "#16294C", 0.22), null, new Point(x, y), wide / (path ? 3 : 1.4), Math.Max(0.6, h * (0.0012 + 0.0022 * depth)));
            }
            Boat(dc, new Point(w * 0.52, h * 0.7), h * 0.1);
            // The near shore: grass, a red house with a lit window, trees.
            var bank = new StreamGeometry();
            using (var g = bank.Open())
            {
                g.BeginFigure(new Point(0, h * 0.68), true, true);
                g.BezierTo(new Point(w * 0.16, h * 0.63), new Point(w * 0.3, h * 0.72), new Point(w * 0.44, h * 0.86), true, false);
                g.BezierTo(new Point(w * 0.56, h * 0.97), new Point(w * 0.76, h * 0.95), new Point(w, h * 0.88), true, false);
                g.PolyLineTo(new[] { new Point(w, h), new Point(0, h) }, true, false);
            }
            bank.Freeze();
            dc.DrawGeometry(Down(("#5E8F3E", 0), ("#33602B", 0.45), ("#1B3A1D", 1)), null, bank);
            dc.PushClip(bank);
            for (int i = 0; i < 700; i++)
            {
                double x = w * random.NextDouble(), y = h * (0.64 + 0.36 * random.NextDouble()), up = h * (0.008 + 0.014 * random.NextDouble());
                dc.DrawLine(new Pen(Solid(random.Next(3) == 0 ? "#A3C36B" : "#22451F", 0.5), Math.Max(0.7, h / 720)), new Point(x, y), new Point(x + up * 0.3, y - up));
            }
            dc.Pop();
            House(dc, new Point(w * 0.15, h * 0.7), h * 0.17);
            foreach (var (x, y, tall) in new[] { (0.035, 0.76, 0.44), (0.305, 0.79, 0.3), (0.345, 0.83, 0.24), (0.9, 0.95, 0.42), (0.965, 0.97, 0.55) })
                Tree(dc, new Point(w * x, h * y), h * tall, random);
        }
        var picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        picture.Freeze();
        return picture;
    }

    private static void Hills(DrawingContext dc, double w, double shore, double tall, string top, string bottom, int seed)
    {
        double Height(double x) => tall * (0.5 + 0.28 * Math.Sin(x * 5.1 + seed) + 0.16 * Math.Sin(x * 12.7 + seed * 2) + 0.06 * Math.Sin(x * 31 + seed * 3) + 0.025 * Math.Sin(x * 83 + seed));
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(0, shore), true, true);
            for (int i = 0; i <= 240; i++) g.LineTo(new Point(w * i / 240, shore - Height(i / 240.0)), true, true);
            g.LineTo(new Point(w, shore), true, true);
        }
        shape.Freeze();
        dc.DrawGeometry(Down((top, 0), (bottom, 1)), null, shape);
    }

    private static void Boat(DrawingContext dc, Point at, double size)
    {
        dc.DrawEllipse(Solid("#101C33", 0.35), null, new Point(at.X, at.Y + size * 0.12), size * 0.75, size * 0.07);
        dc.DrawGeometry(Solid("#F2B705"), null, Shape((at.X - size * 0.7, at.Y - size * 0.12), (at.X + size * 0.72, at.Y - size * 0.15), (at.X + size * 0.46, at.Y + size * 0.12), (at.X - size * 0.46, at.Y + size * 0.12)));
        dc.DrawGeometry(Solid("#B7410E"), null, Shape((at.X - size * 0.66, at.Y - size * 0.05), (at.X + size * 0.67, at.Y - size * 0.08), (at.X + size * 0.6, at.Y), (at.X - size * 0.58, at.Y)));
        dc.DrawLine(new Pen(Solid("#5B3A1E"), size * 0.035), new Point(at.X, at.Y - size * 0.12), new Point(at.X, at.Y - size * 1.3));
        dc.DrawGeometry(Solid("#F8FAFC"), null, Shape((at.X + size * 0.05, at.Y - size * 1.25), (at.X + size * 0.55, at.Y - size * 0.25), (at.X + size * 0.05, at.Y - size * 0.25)));
        dc.DrawGeometry(Solid("#DCE4F0"), null, Shape((at.X - size * 0.05, at.Y - size * 1.1), (at.X - size * 0.05, at.Y - size * 0.25), (at.X - size * 0.42, at.Y - size * 0.25)));
    }

    private static void House(DrawingContext dc, Point at, double size)
    {
        dc.DrawRectangle(Solid("#B3261E"), null, new Rect(at.X - size * 0.6, at.Y - size * 0.62, size * 1.2, size * 0.66));
        for (int i = 1; i < 12; i++) dc.DrawLine(new Pen(Solid("#7E1812", 0.7), Math.Max(0.6, size * 0.008)), new Point(at.X - size * 0.6 + size * 0.1 * i, at.Y - size * 0.62), new Point(at.X - size * 0.6 + size * 0.1 * i, at.Y + size * 0.04));
        dc.DrawGeometry(Solid("#3B2A2A"), null, Shape((at.X - size * 0.72, at.Y - size * 0.6), (at.X, at.Y - size * 1.12), (at.X + size * 0.72, at.Y - size * 0.6)));
        dc.DrawRectangle(Solid("#5A3A2C"), null, new Rect(at.X + size * 0.3, at.Y - size * 1.12, size * 0.12, size * 0.32));
        dc.DrawRectangle(Solid("#FFD66B"), new Pen(Solid("#FFF7E0"), size * 0.03), new Rect(at.X - size * 0.42, at.Y - size * 0.44, size * 0.28, size * 0.24));
        dc.DrawLine(new Pen(Solid("#FFF7E0"), size * 0.02), new Point(at.X - size * 0.28, at.Y - size * 0.44), new Point(at.X - size * 0.28, at.Y - size * 0.2));
        dc.DrawRectangle(Solid("#F1E7D6"), null, new Rect(at.X + size * 0.12, at.Y - size * 0.4, size * 0.24, size * 0.44));
    }

    private static void Tree(DrawingContext dc, Point at, double tall, Random random)
    {
        dc.DrawRectangle(Solid("#2A1D14"), null, new Rect(at.X - tall * 0.018, at.Y - tall * 0.2, tall * 0.036, tall * 0.2));
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            const int Rows = 11;
            g.BeginFigure(new Point(at.X, at.Y - tall), true, true);
            for (int side = 1; side >= -1; side -= 2)
                for (int i = 1; i <= Rows; i++)
                {
                    int k = side > 0 ? i : Rows + 1 - i;
                    double y = at.Y - tall + tall * 0.9 * k / Rows, wide = tall * 0.21 * Math.Pow(k / (double)Rows, 0.8) * (0.85 + 0.3 * random.NextDouble());
                    var tip = new Point(at.X + side * wide, y);
                    var inner = new Point(at.X + side * wide * 0.45, y - tall * 0.012);
                    if (side > 0) { g.LineTo(tip, true, true); g.LineTo(inner, true, true); } else { g.LineTo(inner, true, true); g.LineTo(tip, true, true); }
                }
        }
        shape.Freeze();
        dc.DrawGeometry(Down(("#1F3B2C", 0), ("#0E1F18", 1)), null, shape);
    }

    private static Geometry Shape(params (double X, double Y)[] points)
    {
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(points[0].X, points[0].Y), true, true);
            g.PolyLineTo(points.Skip(1).Select(p => new Point(p.X, p.Y)).ToList(), true, true);
        }
        shape.Freeze();
        return shape;
    }
}

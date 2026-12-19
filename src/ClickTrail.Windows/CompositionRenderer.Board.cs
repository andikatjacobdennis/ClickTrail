using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The board's own things: a duster that wipes the writing away in back-and-forth sweeps (felt on a wooden block for a
/// chalkboard, a felt eraser for a whiteboard) with chalk dust rising and falling behind it, and smoke that drifts over
/// the stage or a part of it. All of it is worked out from the time alone, so each frame is the same on every render.
/// </summary>
public sealed partial class CompositionRenderer
{
    private readonly Dictionary<int, Brush> _smokePuffs = new();

    /// <summary>
    /// The change into a scene by a duster: the scene before stays where the duster has not been yet, the new one shows
    /// where it has, and chalk dust floats behind it. <paramref name="t"/> runs from 0 to 1 over the change.
    /// </summary>
    private void DrawDusterChange(DrawingContext dc, int prev, double prevLocal, int scene, double local, double t)
    {
        var area = new Rect(_width * 0.04, _height * 0.05, _width * 0.92, _height * 0.9);
        double size = 150 * U, span = 0.88;
        double done = Math.Clamp(t / span, 0, 1);
        DrawScene(dc, scene, local);
        var gone = Wiped(area, size, done);
        var kept = Geometry.Combine(new RectangleGeometry(new Rect(0, 0, _width, _height)), gone, GeometryCombineMode.Exclude, null);
        kept.Freeze();
        dc.PushClip(kept);
        DrawBackground(dc);
        DrawScene(dc, prev, prevLocal);
        dc.Pop();
        var before = C.Scenes[prev];
        bool chalk = before.Board != "whiteboard";
        double length = _timeline.TransitionLength(scene);
        var dust = before.Board == "whiteboard" ? Color.FromRgb(0xB8, 0xBE, 0xC6) : Color.FromRgb(0xF4, 0xF1, 0xE6);
        DrawDust(dc, area, size, 0, length * span, local, dust, scene * 17);
        int sweeps = Sweeps(area, size), sweep = (int)Math.Min(sweeps - 1, done * sweeps);
        double fade = Math.Clamp(Math.Min(t / 0.04, (1 - t) / (1 - span)), 0, 1);
        DrawDuster(dc, DusterAt(area, size, done), size, chalk, sweep % 2 == 0 ? 6 : -6, fade);
    }

    /// <summary>
    /// A smoke overlay: over the frame, or the part of it given by x, y (its centre), width and height as shares of
    /// the frame. It rises, or drifts toward toX, toY; "size" is how thick it is. It thickens and thins over a second.
    /// </summary>
    private void DrawSmokeOverlay(DrawingContext dc, int index, Core.Video.Overlay o, double local)
    {
        double a = _timeline.OverlayOpacity(index, o, local);
        if (a <= 0) return;
        a *= Math.Clamp((local - o.Start) / 1.0, 0, 1);
        if (o.End is { } end) a *= Math.Clamp((end - local) / 1.0, 0, 1);
        if (a <= 0) return;
        double w = _width * (o.Width ?? 1), h = _height * (o.Height ?? 1);
        double cx = _width * (o.X ?? 0.5), cy = _height * (o.Y ?? 0.5);
        var area = new Rect(cx - w / 2, cy - h / 2, w, h);
        var wind = new Vector(0, -0.06);
        if (o.ToX is { } tx && o.ToY is { } ty && new Vector(tx - (o.X ?? 0.5), ty - (o.Y ?? 0.5)) is { Length: > 1e-6 } toward)
        {
            toward.Normalize();
            wind = toward * 0.08;
        }
        var colour = ColourOf(o.Color, Color.FromRgb(0xD8, 0xDC, 0xE2));
        DrawSmoke(dc, area, o.Size ?? 0.5, colour, wind, local - o.Start, index * 97 + (int)(o.Start * 10), a);
    }

    /// <summary>How many sweeps a duster makes over an area: about one for each 1.6 duster heights of it.</summary>
    internal static int Sweeps(Rect area, double duster) => Math.Clamp((int)Math.Ceiling(area.Height / (duster * 1.6)), 1, 8);

    /// <summary>
    /// Where the duster is, <paramref name="done"/> (0 to 1) of the way through wiping <paramref name="area"/>: sweeps
    /// left to right, then right to left a band lower, and so on, with a short turn at each end.
    /// </summary>
    internal static Point DusterAt(Rect area, double duster, double done)
    {
        int sweeps = Sweeps(area, duster);
        double band = area.Height / sweeps;
        double along = Math.Clamp(done, 0, 1) * sweeps;
        int k = Math.Min(sweeps - 1, (int)along);
        double f = VideoPlan.Ease(along - k);
        bool rightward = k % 2 == 0;
        double x = rightward ? area.Left + area.Width * f : area.Right - area.Width * f;
        // A slight dip in the middle of each sweep, as an arm swings.
        double y = area.Top + band * (k + 0.5) + Math.Sin(Math.PI * f) * band * 0.12;
        return new Point(x, y);
    }

    /// <summary>The part of <paramref name="area"/> the duster has wiped so far: the bands it finished and the part of this one behind it.</summary>
    internal static Geometry Wiped(Rect area, double duster, double done)
    {
        int sweeps = Sweeps(area, duster);
        double band = area.Height / sweeps;
        double along = Math.Clamp(done, 0, 1) * sweeps;
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        double pad = duster * 0.35;
        for (int k = 0; k < sweeps; k++)
        {
            double top = area.Top + band * k - pad, height = band + pad * 2;
            if (along >= k + 1) group.Children.Add(new RectangleGeometry(new Rect(area.Left - pad, top, area.Width + pad * 2, height)));
            else if (along > k)
            {
                var at = DusterAt(area, duster, along / sweeps);
                group.Children.Add(k % 2 == 0
                    ? new RectangleGeometry(new Rect(area.Left - pad, top, Math.Max(0, at.X - area.Left + duster * 0.5 + pad), height))
                    : new RectangleGeometry(new Rect(at.X - duster * 0.5, top, Math.Max(0, area.Right - at.X + duster * 0.5 + pad), height)));
                break;
            }
            else break;
        }
        group.Freeze();
        return group;
    }

    /// <summary>
    /// A duster seen from above at <paramref name="at"/>: for a chalkboard a wooden block with grey felt dusty with chalk,
    /// for a whiteboard a dark plastic grip on a felt pad. Tilted a little the way it is moving.
    /// </summary>
    private void DrawDuster(DrawingContext dc, Point at, double size, bool chalk, double tilt, double opacity = 1)
    {
        if (opacity <= 0) return;
        dc.PushOpacity(opacity);
        dc.PushTransform(new RotateTransform(tilt, at.X, at.Y));
        double w = size * 2.1, h = size;
        var body = new Rect(at.X - w / 2, at.Y - h / 2, w, h);
        Brush Solid(Color c) => Frozen(new SolidColorBrush(c));
        // Its shadow on the board.
        dc.DrawRoundedRectangle(Solid(Color.FromArgb(0x40, 0, 0, 0)), null, new Rect(body.X + size * 0.12, body.Y + size * 0.18, w, h), size * 0.18, size * 0.18);
        var felt = chalk ? Color.FromRgb(0x9C, 0xA3, 0xAF) : Color.FromRgb(0x4B, 0x55, 0x63);
        dc.DrawRoundedRectangle(Solid(felt), null, body, size * 0.16, size * 0.16);
        var top = new Rect(body.X + size * 0.08, body.Y + size * 0.08, w - size * 0.16, h * 0.62);
        if (chalk)
        {
            var wood = new LinearGradientBrush(Color.FromRgb(0xB0, 0x7A, 0x45), Color.FromRgb(0x85, 0x55, 0x2A), 90);
            wood.Freeze();
            dc.DrawRoundedRectangle(wood, null, top, size * 0.12, size * 0.12);
            // The grain of the wood.
            var grain = new Pen(Solid(Color.FromArgb(0x50, 0x5A, 0x34, 0x15)), Math.Max(1, size * 0.025));
            for (int i = 1; i < 4; i++)
                dc.DrawLine(grain, new Point(top.X + size * 0.1, top.Y + top.Height * i / 4), new Point(top.Right - size * 0.1, top.Y + top.Height * i / 4 + size * 0.03 * (i % 2 == 0 ? 1 : -1)));
            // Chalk dust caught in the felt.
            dc.DrawRectangle(Texture("chalk", Color.FromArgb(0xFF, 0xF4, 0xF1, 0xE6), size * 0.8), null, new Rect(body.X, top.Bottom, w, body.Bottom - top.Bottom));
        }
        else
        {
            var grip = new LinearGradientBrush(Color.FromRgb(0x33, 0x41, 0x55), Color.FromRgb(0x1E, 0x29, 0x3B), 90);
            grip.Freeze();
            dc.DrawRoundedRectangle(grip, null, top, size * 0.3, size * 0.3);
            dc.DrawRoundedRectangle(Solid(Readable(Accent)), null, new Rect(top.X + top.Width * 0.3, top.Y + top.Height * 0.3, top.Width * 0.4, top.Height * 0.4), size * 0.1, size * 0.1);
        }
        dc.Pop();
        dc.Pop();
    }

    /// <summary>
    /// Chalk dust from a duster that started at <paramref name="from"/> and is <paramref name="since"/> seconds into its
    /// wipe: specks shaken off along its path that float a little, drift down and fade.
    /// </summary>
    private void DrawDust(DrawingContext dc, Rect area, double duster, double from, double length, double now, Color colour, int seed)
    {
        double since = now - from;
        if (since <= 0) return;
        var rnd = new Random(seed);
        int count = (int)Math.Clamp(area.Width * area.Height / (duster * duster) * 1.2, 20, 160);
        var brush = Frozen(new SolidColorBrush(colour));
        for (int i = 0; i < count; i++)
        {
            double born = rnd.NextDouble() * length;           // when along the wipe it was shaken off
            double life = 0.9 + rnd.NextDouble() * 0.9;
            double dx = (rnd.NextDouble() - 0.5) * duster * 1.2, dy = (rnd.NextDouble() - 0.5) * duster * 0.6;
            double drift = (rnd.NextDouble() - 0.5) * duster * 0.8, r = duster * (0.012 + rnd.NextDouble() * 0.03);
            double age = since - born;
            if (age < 0 || age > life) continue;
            var at = DusterAt(area, duster, born / length);
            double k = age / life;
            // Puffed up a little, then falling as it slows.
            var p = new Point(at.X + dx + drift * k, at.Y + dy - duster * 0.35 * Math.Sin(Math.PI * Math.Min(1, k * 1.6)) + duster * 0.9 * k * k);
            dc.PushOpacity(0.55 * (1 - k));
            dc.DrawEllipse(brush, null, p, r * (1 + k), r * (1 + k));
            dc.Pop();
        }
        // A soft cloud where the duster is now.
        if (since < length + 0.6)
        {
            var at = DusterAt(area, duster, Math.Min(1, since / length));
            double fade = since < length ? 1 : 1 - (since - length) / 0.6;
            var cloud = new RadialGradientBrush(Color.FromArgb((byte)(0x38 * fade), colour.R, colour.G, colour.B), Color.FromArgb(0, colour.R, colour.G, colour.B));
            cloud.Freeze();
            dc.DrawEllipse(cloud, null, at, duster * 1.8, duster * 1.1);
        }
    }

    /// <summary>A puff of smoke: a soft round cloud with uneven, wispy edges, made once for each colour.</summary>
    private Brush SmokePuff(Color colour)
    {
        int key = colour.GetHashCode();
        if (_smokePuffs.TryGetValue(key, out var known)) return known;
        const int size = 128;
        var rnd = new Random(41);
        // Noise at three sizes, added up, gives the wisps.
        double[,] Layer(int cells)
        {
            var grid = new double[cells + 1, cells + 1];
            for (int y = 0; y <= cells; y++) for (int x = 0; x <= cells; x++) grid[x, y] = rnd.NextDouble();
            return grid;
        }
        var layers = new[] { (Layer(4), 4, 0.55), (Layer(8), 8, 0.3), (Layer(16), 16, 0.15) };
        double Sample(double[,] grid, int cells, double u, double v)
        {
            double gx = u * cells, gy = v * cells;
            int x0 = Math.Min(cells - 1, (int)gx), y0 = Math.Min(cells - 1, (int)gy);
            double fx = gx - x0, fy = gy - y0;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            double a = grid[x0, y0] + (grid[x0 + 1, y0] - grid[x0, y0]) * fx;
            double b = grid[x0, y0 + 1] + (grid[x0 + 1, y0 + 1] - grid[x0, y0 + 1]) * fx;
            return a + (b - a) * fy;
        }
        var pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double u = (x + 0.5) / size, v = (y + 0.5) / size;
                double d = Math.Sqrt((u - 0.5) * (u - 0.5) + (v - 0.5) * (v - 0.5)) * 2;
                double noise = layers.Sum(l => Sample(l.Item1, l.Item2, u, v) * l.Item3);
                double alpha = Math.Clamp((1 - d * (0.55 + 0.95 * noise)) * 1.5, 0, 1);
                alpha *= alpha * (0.3 + 0.7 * noise * noise);
                int i = (y * size + x) * 4;
                pixels[i] = colour.B;
                pixels[i + 1] = colour.G;
                pixels[i + 2] = colour.R;
                pixels[i + 3] = (byte)(alpha * 255);
            }
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        bitmap.Freeze();
        var brush = new ImageBrush(bitmap) { Stretch = Stretch.Fill };
        brush.Freeze();
        return _smokePuffs[key] = brush;
    }

    /// <summary>
    /// Smoke through <paramref name="area"/> at <paramref name="time"/> seconds: puffs rise from its lower edge (or come
    /// in from the edge the <paramref name="wind"/> blows from), small at first, growing, turning slowly and thinning
    /// out as they cross it, and new ones behind them. A narrow area makes a plume; the whole frame, a drifting haze.
    /// Not cut at the area's edges: the puffs are soft all round. <paramref name="amount"/> from 0 to 1.
    /// </summary>
    private void DrawSmoke(DrawingContext dc, Rect area, double amount, Color colour, Vector wind, double time, int seed, double opacity = 1)
    {
        if (opacity <= 0 || amount <= 0) return;
        var puff = SmokePuff(colour);
        var rnd = new Random(seed);
        var dir = wind.Length < 1e-6 ? new Vector(0, -1) : wind / wind.Length;
        var across = new Vector(-dir.Y, dir.X);
        double travel = Math.Abs(dir.X) * area.Width + Math.Abs(dir.Y) * area.Height;
        double breadth = Math.Abs(dir.Y) * area.Width + Math.Abs(dir.X) * area.Height;
        double biggest = Math.Min(Math.Min(area.Width, area.Height) * 0.45, breadth * 0.4);
        double pace = Math.Clamp(0.6 / Math.Max(0.01, wind.Length), 3, 14);
        var centre = new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
        var source = centre - dir * travel / 2;
        int count = (int)Math.Clamp(8 + 28 * amount, 8, 36);
        for (int i = 0; i < count; i++)
        {
            double life = pace * (0.8 + rnd.NextDouble() * 0.4), offset = rnd.NextDouble() * life;
            double side = (rnd.NextDouble() - 0.5) * breadth * 0.7, spin = (rnd.NextDouble() - 0.5) * 24;
            double sway = rnd.NextDouble() * Math.PI * 2, grow = 0.35 + rnd.NextDouble() * 0.3;
            double age = (time + offset) % life, k = age / life;
            var at = source + across * (side * (0.6 + 0.6 * k) + Math.Sin(sway + time * 0.5) * breadth * 0.05) + dir * travel * 1.1 * k;
            double r = biggest * grow * (0.3 + 0.7 * Math.Sqrt(k));
            double a = (k < 0.15 ? k / 0.15 : 1 - (k - 0.15) / 0.85) * (0.12 + 0.3 * amount) * opacity;
            if (a <= 0.003) continue;
            dc.PushOpacity(a);
            dc.PushTransform(new RotateTransform(spin * age + i * 37, at.X, at.Y));
            // Each puff a little longer than it is wide, so they never look like rings.
            double stretch = 1.15 + 0.35 * ((i * 0.618) % 1);
            dc.DrawRectangle(puff, null, new Rect(at.X - r * stretch, at.Y - r / stretch, r * 2 * stretch, r * 2 / stretch));
            dc.Pop();
            dc.Pop();
        }
    }
}

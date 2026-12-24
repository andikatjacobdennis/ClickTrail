using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The finer colour settings: the dark and the bright parts on their own, a tint, curves, one colour range changed, black
/// and white by colour, the colours of one picture given to another, and the dark or bright parts made clear.
/// </summary>
public sealed class LookColourTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static (double R, double G, double B) Seen(LookLayer look, double r, double g, double b) => Looks.Grade(Looks.ToneOf(look), null, 0, r, g, b);
    private static (double R, double G, double B) Hex(string hex) { var c = Colour.Parse(hex)!.Value; return (c.R / 255.0, c.G / 255.0, c.B / 255.0); }

    private static void Same((double R, double G, double B) want, (double R, double G, double B) got, double within = 0.5 / 255)
    {
        Assert.True(Math.Abs(want.R - got.R) <= within && Math.Abs(want.G - got.G) <= within && Math.Abs(want.B - got.B) <= within, $"wanted {want}, got {got}");
    }

    // ------------------------------------------------------------------ the dark parts, the bright parts, and a tint

    [Fact]
    public void Shadows_and_highlights_move_their_own_part_and_leave_black_white_and_the_other_part()
    {
        double One(double v, double highlights, double shadows) => Seen(new LookLayer { Highlights = highlights, Shadows = shadows }, v, v, v).R;
        // A quarter of the way from black: 1.5 x 0.25 x 0.75 x 0.75 x 0.75 = 0.158 up.
        Assert.Equal(0.25 + 0.1582, One(0.25, 0, 1), 4);
        Assert.Equal(0.25 - 0.95 * 0.10547, One(0.25, 0, -1), 4);
        Assert.Equal(0.75 - 0.1582, One(0.75, -1, 0), 4);
        Assert.Equal(0.75 + 0.95 * 0.10547, One(0.75, 1, 0), 4);
        foreach (double way in new[] { -1, 1 })
        {
            Assert.Equal(0, One(0, way, way), 9);
            Assert.Equal(1, One(1, way, way), 9);
            Assert.InRange(Math.Abs(One(0.9, 0, way) - 0.9), 0, 0.0015);   // the dark parts' push is gone in the bright ones
            Assert.InRange(Math.Abs(One(0.1, way, 0) - 0.1), 0, 0.0015);
        }
        // A colour keeps its hue, and is not washed out: a dark blue lifted is a brighter blue.
        var (r, g, b) = Seen(new LookLayer { Shadows = 1 }, 0.1, 0.2, 0.5);
        double y = 0.2126 * 0.1 + 0.7152 * 0.2 + 0.0722 * 0.5, up = Looks.Parts(y, 0, 1);
        Assert.Equal(up, 0.2126 * r + 0.7152 * g + 0.0722 * b, 6);
        Assert.Equal((0.5 - 0.2) / (0.2 - 0.1), (b - g) / (g - r), 6);
        Assert.True(b - r > 0.4 && b > 0.55, $"{r} {g} {b}");
        var random = new Random(8);
        for (int i = 0; i < 2000; i++)
        {
            var c = Seen(new LookLayer { Shadows = random.NextDouble() * 2 - 1, Highlights = random.NextDouble() * 2 - 1 }, random.NextDouble(), random.NextDouble(), random.NextDouble());
            Assert.True(Math.Min(c.R, Math.Min(c.G, c.B)) >= -1e-9 && Math.Max(c.R, Math.Max(c.G, c.B)) <= 1 + 1e-9);
        }
        // Whatever is asked, what was brighter stays brighter: no edge turns round, no detail is lost.
        foreach (double h in new[] { -1, -0.5, 0, 0.5, 1 })
            foreach (double s in new[] { -1, -0.5, 0, 0.5, 1 })
                for (int i = 1; i <= 1000; i++)
                    Assert.True(One(i / 1000.0, h, s) > One((i - 1) / 1000.0, h, s), $"{h} {s} at {i}");
    }

    [Fact]
    public void A_tint_goes_from_green_to_pink_keeps_white_as_bright_and_puts_a_green_light_right()
    {
        static double Light(double r, double g, double b) => 0.2126 * Looks.ToLinear(r) + 0.7152 * Looks.ToLinear(g) + 0.0722 * Looks.ToLinear(b);
        foreach (double tint in new[] { -1.0, -0.4, 0.4, 1 })
        {
            var (kr, kg, kb) = Looks.WhiteGains(0, tint);
            Assert.Equal(1, 0.2126 * kr + 0.7152 * kg + 0.0722 * kb, 9);
            Assert.Equal(kr, kb, 9);   // neither warmer nor cooler
            var (r, g, b) = Seen(new LookLayer { Tint = tint }, 0.5, 0.5, 0.5);
            Assert.Equal(Light(0.5, 0.5, 0.5), Light(r, g, b), 3);
            Assert.True(tint > 0 ? r > g && b > g : g > r && g > b);
        }
        // A grey card under a light with 9 % too much green comes out grey again.
        var (_, up, _) = Looks.WhiteGains(0, -0.5);
        var (side, _, _) = Looks.WhiteGains(0, -0.5);
        double grey = 0.2, red = Looks.ToEncoded(grey * side), green = Looks.ToEncoded(grey * up);
        var back = Seen(new LookLayer { Tint = 0.5 }, red, green, red);
        Assert.InRange(Math.Abs(back.R - back.G), 0, 0.006);
        Assert.True(green - red > 0.025);
    }

    // ------------------------------------------------------------------ curves

    [Fact]
    public void A_curve_goes_through_its_points_and_never_swings_past_them()
    {
        var s = new ToneCurve(new[] { new[] { 0.25, 0.18 }, new[] { 0.75, 0.84 } });
        Assert.Equal(0, s.At(0), 9);
        Assert.Equal(0.18, s.At(0.25), 9);
        Assert.Equal(0.84, s.At(0.75), 9);
        Assert.Equal(1, s.At(1), 9);
        for (int i = 1; i <= 1000; i++) Assert.True(s.At(i / 1000.0) >= s.At((i - 1) / 1000.0));
        // A flat part stays flat, in whatever order the points come.
        var flat = new ToneCurve(new[] { new[] { 0.6, 0.5 }, new[] { 0.3, 0.5 } });
        for (double x = 0.3; x <= 0.6; x += 0.01) Assert.Equal(0.5, flat.At(x), 9);
        // One straight line, and points at the ends of one's own: a faded black and a held white.
        var line = new ToneCurve(new[] { new[] { 0.5, 0.5 } });
        for (double x = 0; x <= 1; x += 0.05) Assert.Equal(x, line.At(x), 9);
        var held = new ToneCurve(new[] { new[] { 0, 0.1 }, new[] { 1, 0.9 } });
        Assert.Equal(0.1, held.At(0), 9);
        Assert.Equal(0.5, held.At(0.5), 9);
        Assert.Equal(0.9, held.At(1), 9);
        // Between two points the curve stays between their values, however steep the points are.
        var random = new Random(5);
        for (int n = 0; n < 200; n++)
        {
            var points = Enumerable.Range(1, 5).Select(i => new[] { i / 6.0, random.NextDouble() }).ToList();
            var c = new ToneCurve(points);
            for (int i = 0; i + 1 < points.Count; i++)
                for (int k = 0; k <= 10; k++)
                {
                    double at = points[i][0] + (points[i + 1][0] - points[i][0]) * k / 10;
                    Assert.InRange(c.At(at), Math.Min(points[i][1], points[i + 1][1]) - 1e-9, Math.Max(points[i][1], points[i + 1][1]) + 1e-9);
                }
        }
    }

    [Fact]
    public void Curves_change_brightness_first_and_then_each_colour_and_take_the_quick_way()
    {
        var look = new LookLayer { Curves = new LookCurves { All = new() { new[] { 0.5, 0.6 } }, Blue = new() { new[] { 0.6, 0.4 } } } };
        var (r, g, b) = Seen(look, 0.5, 0.5, 0.5);
        Assert.Equal(0.6, r, 9);
        Assert.Equal(0.6, g, 9);
        Assert.Equal(0.4, b, 9);
        // Worked out for each of red, green and blue in small tables, as the everyday adjustments are.
        var curves = Looks.Curves(look)!;
        uint made = curves.Apply(0xFF808080);
        Assert.InRange(Math.Abs((int)(made & 255) - 0x66), 0, 2);
        Assert.InRange(Math.Abs((int)(made >> 8 & 255) - 0x99), 0, 2);
        Assert.InRange(Math.Abs((int)(made >> 16 & 255) - 0x99), 0, 2);
        Assert.False(Looks.ChangesColour(new LookLayer { Curves = new LookCurves() }));
    }


    // ------------------------------------------------------------------ one colour range

    [Fact]
    public void One_colour_becomes_another_with_its_shades_and_greys_and_other_colours_stay_exactly()
    {
        var look = new LookLayer { Change = new() { new ColourChange { From = "#2563EB", To = "#14B8A6" } } };
        Same(Hex("#14B8A6"), Seen(look, Hex("#2563EB").R, Hex("#2563EB").G, Hex("#2563EB").B));
        // Greys, black, white, and the colours of a page that are not blue: the very same.
        for (int v = 0; v <= 255; v += 5) Same((v / 255.0, v / 255.0, v / 255.0), Seen(look, v / 255.0, v / 255.0, v / 255.0), 1e-9);
        foreach (string other in new[] { "#DC2626", "#F59E0B", "#16A34A", "#DB2777", "#334155", "#F8FAFC", "#64748B" }) Same(Hex(other), Seen(look, Hex(other).R, Hex(other).G, Hex(other).B), 1.0 / 255);
        // Its shades go with it: a pale blue turns to a pale teal, a deep one to a deep teal, each about as light as it was beside the other.
        double to = ColourWheel.Of(Hex("#14B8A6").R, Hex("#14B8A6").G, Hex("#14B8A6").B).H;
        double last = 1;
        foreach (string blue in new[] { "#BFDBFE", "#93C5FD", "#60A5FA", "#3B82F6", "#1D4ED8", "#1E3A8A" })
        {
            var (r, g, b) = Hex(blue);
            var (nr, ng, nb) = Seen(look, r, g, b);
            var (l, _, h) = ColourWheel.Of(nr, ng, nb);
            Assert.InRange(Math.Abs(h - to), 0, 14);
            Assert.True(l < last, $"{blue}: {l} after {last}");
            last = l;
        }
        // A quiet colour named is changed altogether too, and the greys beside it are still left.
        var quiet = new LookLayer { Change = new() { new ColourChange { From = "#7C8FB8", To = "#8FB87C" } } };
        Same(Hex("#8FB87C"), Seen(quiet, Hex("#7C8FB8").R, Hex("#7C8FB8").G, Hex("#7C8FB8").B));
        Same((0.5, 0.5, 0.5), Seen(quiet, 0.5, 0.5, 0.5), 1e-9);
        // Twice in one look: each colour goes to its own.
        look.Change!.Add(new ColourChange { From = "#DC2626", To = "#7C3AED" });
        Same(Hex("#7C3AED"), Seen(look, Hex("#DC2626").R, Hex("#DC2626").G, Hex("#DC2626").B));
        Same(Hex("#14B8A6"), Seen(look, Hex("#2563EB").R, Hex("#2563EB").G, Hex("#2563EB").B));
    }

    [Fact]
    public void The_edge_of_a_range_is_soft_all_round()
    {
        // All of it in the inner half, none past the end, less and less between; greys never.
        Assert.Equal(1, ChangeSet.Share(0.6, 0.2, 260, 260, 30), 9);
        Assert.Equal(1, ChangeSet.Share(0.6, 0.2, 274, 260, 30), 9);
        Assert.Equal(0.5, ChangeSet.Share(0.6, 0.2, 282.5, 260, 30), 9);
        Assert.Equal(0, ChangeSet.Share(0.6, 0.2, 291, 260, 30), 9);
        Assert.Equal(0.5, ChangeSet.Share(0.6, 0.2, 7.5, 345, 30), 9);   // round the end of the wheel
        Assert.Equal(0, ChangeSet.Share(0.6, 0.0, 260, 260, 30), 9);
        // Along any line of colours, a small step in gives a small step out: no hard edge shows in a picture with soft colours.
        var look = new LookLayer { Change = new() { new ColourChange { From = "#2563EB", To = "#F97316", Range = 40 } } };
        double most = 0;
        for (int hue = 0; hue < 360; hue += 5)
            for (int i = 1; i <= 100; i++)
            {
                var one = ColourWheel.Seen(0.6, 0.002 * i, hue); var two = ColourWheel.Seen(0.6, 0.002 * (i - 1), hue);
                var (r, g, b) = Seen(look, one.R, one.G, one.B); var (r2, g2, b2) = Seen(look, two.R, two.G, two.B);
                most = Math.Max(most, Math.Max(Math.Abs(r - r2), Math.Max(Math.Abs(g - g2), Math.Abs(b - b2))));
            }
        Assert.InRange(most, 0, 0.06);
    }

    // ------------------------------------------------------------------ black and white

    [Fact]
    public void Black_and_white_turns_each_colour_as_bright_as_asked_and_text_stays_as_it_is()
    {
        // As the eye sees it, unless told otherwise.
        var plain = new LookLayer { Grey = new GreyMix() };
        var random = new Random(3);
        for (int i = 0; i < 500; i++)
        {
            double r = random.NextDouble(), g = random.NextDouble(), b = random.NextDouble(), y = 0.3 * r + 0.59 * g + 0.11 * b;
            Same((y, y, y), Seen(plain, r, g, b), 1e-9);
        }
        // A red cap as bright as a green field in plain black and white (about 0.4), told apart with a mix.
        var mix = new GreyMix { Red = 0.9, Green = 0.2, Yellow = 0.7, Cyan = 0.5, Blue = 0.05, Magenta = 0.6 };
        var look = new LookLayer { Grey = mix };
        foreach (var (hex, want) in new[] { ("#FF0000", 0.9), ("#00FF00", 0.2), ("#FFFF00", 0.7), ("#00FFFF", 0.5), ("#0000FF", 0.05), ("#FF00FF", 0.6), ("#FFFFFF", 1.0), ("#000000", 0), ("#808080", 128 / 255.0) })
            Same((want, want, want), Seen(look, Hex(hex).R, Hex(hex).G, Hex(hex).B), 1e-9);
        // Half as strong a red is half white, half red's own brightness.
        Same((0.5 + 0.5 * 0.9, 0.5 + 0.5 * 0.9, 0.5 + 0.5 * 0.9), Seen(look, 1, 0.5, 0.5), 1e-9);
        // The table a frame goes through says the same, to a step of 1 in 255, although colours take turns at being the brightest.
        var table = Looks.Table(look, null)!;
        for (int i = 0; i < 2000; i++)
        {
            double r = random.NextDouble(), g = random.NextDouble(), b = random.NextDouble();
            Same(Seen(look, r, g, b), table.Apply(r, g, b), 0.6 / 255);
        }
    }

    [Theory]
    [InlineData("brown", true)]
    [InlineData("blue", false)]
    [InlineData("#9C6B3D", true)]
    public void A_tint_over_the_greys_keeps_black_and_white_pure_and_every_grey_as_bright(string tint, bool warm)
    {
        var look = new LookLayer { Grey = new GreyMix { Tint = tint, TintStrength = 1 } };
        Same((0, 0, 0), Seen(look, 0, 0, 0), 1e-9);
        Same((1, 1, 1), Seen(look, 1, 1, 1), 1e-9);
        for (double v = 0.1; v < 0.95; v += 0.1)
        {
            var (r, g, b) = Seen(look, v, v, v);
            Assert.True(warm ? r > g && g > b : b > g && g > r, $"{v}: {r} {g} {b}");
            Assert.InRange(Math.Abs(0.2126 * r + 0.7152 * g + 0.0722 * b - v), 0, 0.03);
        }
    }

    // ------------------------------------------------------------------ the colours of another picture

    /// <summary>A made page: a pale bar, text, a photo with many colours, buttons.</summary>
    private static (int R, int G, int B, int A) Page(int x, int y, int w, int h)
    {
        if (y < h / 10) return (226, 232, 240, 255);
        if (x > w / 2 && y > h / 4 && y < h * 3 / 4)
        {
            double u = (x - w / 2.0) / (w / 2.0), v = (y - h / 4.0) / (h / 2.0);
            return ((int)(40 + 190 * u), (int)(60 + 150 * v), (int)(200 - 150 * u * v), 255);
        }
        if (x > w / 16 && x < w / 4 && y > h * 3 / 5 && y < h * 7 / 10) return (37, 99, 235, 255);
        if (x > w / 16 && x < w * 2 / 5 && y > h / 5 && y < h / 2 && y / 6 % 2 == 0 && x / 5 % 3 != 0) return (15, 23, 42, 255);
        return (248, 250, 252, 255);
    }

    private static byte[] Changed(byte[] p, Func<double, double, double, (double R, double G, double B)> to)
    {
        var o = (byte[])p.Clone();
        for (int i = 0; i < p.Length; i += 4)
        {
            var (r, g, b) = to(p[i + 2] / 255.0, p[i + 1] / 255.0, p[i] / 255.0);
            o[i] = (byte)Math.Clamp(Math.Round(b * 255), 0, 255); o[i + 1] = (byte)Math.Clamp(Math.Round(g * 255), 0, 255); o[i + 2] = (byte)Math.Clamp(Math.Round(r * 255), 0, 255);
        }
        return o;
    }

    private static double Apart(byte[] a, byte[] b)
    {
        double sum = 0;
        for (int i = 0; i < a.Length; i++) if (i % 4 != 3) sum += Math.Abs(a[i] - b[i]);
        return sum / (a.Length / 4 * 3);
    }

    [Fact]
    public void A_screenshot_from_a_warmer_paler_darker_screen_comes_back_to_the_colours_of_the_other_machine()
    {
        const int w = 480, h = 300;
        var good = ColourFinishTests.Pixels(w, h, (x, y) => Page(x, y, w, h));
        var like = PictureColours.Of(good, w, h)!;
        foreach (var (name, change) in new (string, Func<double, double, double, (double, double, double)>)[]
        {
            // A warm screen: less blue, a little less green.
            ("warm", (r, g, b) => (r, g * 0.95, b * 0.82)),
            // A pale one: black is lifted, white held.
            ("pale", (r, g, b) => (0.12 + 0.8 * r, 0.12 + 0.8 * g, 0.12 + 0.8 * b)),
            // A dark one: the middle is pushed down.
            ("dark", (r, g, b) => (Math.Pow(r, 1.4), Math.Pow(g, 1.4), Math.Pow(b, 1.4))),
            // All three together.
            ("all", (r, g, b) => (0.06 + 0.86 * Math.Pow(r, 1.25), 0.06 + 0.82 * Math.Pow(g, 1.25), 0.06 + 0.7 * Math.Pow(b, 1.25))),
        })
        {
            var off = Changed(good, change);
            double before = Apart(off, good);
            PictureMatch.Make(off, w, h, like, 1)!.Apply(off, w, h);
            double after = Apart(off, good);
            Assert.True(before > 6, $"{name}: {before}");
            Assert.True(after < 1.8, $"{name}: from {before:0.0} to {after:0.0} levels");
        }
        // Itself is left as it is, and half the strength goes half the way.
        var same = (byte[])good.Clone();
        PictureMatch.Make(same, w, h, like, 1)!.Apply(same, w, h);
        Assert.InRange(Apart(same, good), 0, 0.6);
        var half = Changed(good, (r, g, b) => (r, g * 0.95, b * 0.82));
        double whole = Apart(half, good);
        PictureMatch.Make(half, w, h, like, 0.5)!.Apply(half, w, h);
        Assert.InRange(Apart(half, good) / whole, 0.42, 0.58);
    }

    [Fact]
    public void Matching_pictures_of_quite_different_things_has_limits_and_a_plain_picture_is_left_alone()
    {
        const int w = 200, h = 120;
        var page = ColourFinishTests.Pixels(w, h, (x, y) => Page(x, y, w, h));
        // Nearly black all over, with a little light: a page matched to it is not pressed into the dark.
        var night = ColourFinishTests.Pixels(w, h, (x, y) => (x / 8, x / 8, x / 7, 255));
        var made = (byte[])page.Clone();
        PictureMatch.Make(made, w, h, PictureColours.Of(night, w, h)!, 1)!.Apply(made, w, h);
        var c = PictureColours.Of(made, w, h)!;
        Assert.True(c.High[1] - c.Low[1] >= (255 - 23) / 2.0 - 16, $"{c.Low[1]} to {c.High[1]}");
        // One flat colour says nothing about light: nothing happens.
        var flat = ColourFinishTests.Pixels(w, h, (_, _) => (90, 140, 200, 255));
        var alike = (byte[])flat.Clone();
        PictureMatch.Make(alike, w, h, PictureColours.Of(page, w, h)!, 1)!.Apply(alike, w, h);
        Assert.InRange(Apart(alike, flat), 0, 30);
        Assert.Null(PictureColours.Of(new byte[w * h * 4], w, h));   // all see-through
    }

    // ------------------------------------------------------------------ dark or bright parts made clear

    [Fact]
    public void Sparks_filmed_on_black_look_the_same_on_black_and_light_up_what_they_are_laid_on()
    {
        const int w = 256, h = 4;
        // From black to a full orange glow, to white.
        var filmed = ColourFinishTests.Pixels(w, h, (x, _) => (Math.Min(255, x * 2), Math.Min(255, x * 5 / 4), x / 3, 255));
        var key = (byte[])filmed.Clone();
        PictureFixer.Apply(key, w, h, new PictureFix { Key = "dark", KeyFrom = 0 });
        for (int x = 0; x < w; x++)
        {
            int i = x * 4;
            double a = key[i + 3] / 255.0;
            Assert.Equal(Math.Max(filmed[i + 2], Math.Max(filmed[i + 1], filmed[i])), key[i + 3]);
            for (int c = 0; c < 3; c++)
            {
                // Over black it is what was filmed; over a grey it is that and the grey that shows through.
                Assert.InRange(Math.Abs(key[i + c] * a - filmed[i + c]), 0, 1.01);
                double over = key[i + c] * a + 120 * (1 - a);
                Assert.InRange(Math.Abs(over - (filmed[i + c] + 120 * (1 - a))), 0, 1.01);
            }
        }
        Assert.Equal(0, key[3]);
    }

    [Fact]
    public void Ink_on_white_paper_is_kept_and_the_paper_is_clear_with_a_soft_or_a_hard_edge()
    {
        const int w = 101, h = 2;
        var paper = ColourFinishTests.Pixels(w, h, (x, _) => { int v = 255 - x * 255 / 100; return (v, v, Math.Min(255, v + 40), 255); });
        byte[] Keyed(PictureFix f) { var p = (byte[])paper.Clone(); PictureFixer.Apply(p, w, h, f); return p; }
        var soft = Keyed(new PictureFix { Key = "bright" });
        Assert.Equal(0, soft[3]);
        Assert.Equal(0, soft[4 * 3 + 3]);                    // near white is clear too
        Assert.True(soft[100 * 4 + 3] > 250);                // the ink is solid
        Assert.InRange(soft[50 * 4 + 3], 110, 135);          // half grey, half clear
        var hard = Keyed(new PictureFix { Key = "bright", KeyFrom = 0.3, KeySoft = 0.1 });
        Assert.Equal(0, hard[28 * 4 + 3]);
        Assert.Equal(255, hard[40 * 4 + 3]);
        Assert.Equal(paper[60 * 4], hard[60 * 4]);           // what is solid keeps its own colour
    }

    // ------------------------------------------------------------------ in a video

    [Fact]
    public void The_picture_to_try_looks_on_has_every_colour_and_is_the_same_each_time()
    {
        var one = ThumbnailMaker.OnSta(() => SamplePicture.Lake(1280, 720));
        var two = ThumbnailMaker.OnSta(() => SamplePicture.Lake(1280, 720));
        static byte[] Px(BitmapSource b) { var p = new byte[b.PixelWidth * b.PixelHeight * 4]; b.CopyPixels(p, b.PixelWidth * 4, 0); return p; }
        byte[] pixels = Px(one);
        Assert.Equal(pixels, Px(two));
        var hues = new int[6];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            var (_, c, h) = ColourWheel.Of(pixels[i + 2] / 255.0, pixels[i + 1] / 255.0, pixels[i] / 255.0);
            if (c > 0.08) hues[(int)(h / 60) % 6]++;
        }
        Assert.True(hues[0] > 500 && hues[1] > 500 && hues[2] > 500 && hues[4] > 500, string.Join(" ", hues));   // red, yellow, green, blue
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } keep)
        {
            Directory.CreateDirectory(keep);
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(one) } };
            using var s = System.IO.File.Create(Path.Combine(keep, "lake.png"));
            encoder.Save(s);
        }
    }

    private string File(string name, int w, int h, Func<int, int, (int R, int G, int B, int A)> at)
    {
        string path = Path.Combine(_dir.Path, name);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, ColourFinishTests.Pixels(w, h, at), w * 4)));
        using var s = System.IO.File.Create(path);
        encoder.Save(s);
        return path;
    }

    [Fact]
    public async Task Every_new_colour_setting_is_seen_in_the_video_and_a_frame_is_described_as_it_is_drawn()
    {
        string page = File("page.png", 640, 400, (x, y) => Page(x, y, 640, 400)), warm = File("warm.png", 640, 400, (x, y) => { var (r, g, b, _) = Page(x, y, 640, 400); return (r, g * 9 / 10, b * 7 / 10, 255); });
        async Task<byte[]> Drawn(LookLayer? look, PictureFix? fix = null)
        {
            var c = new VideoComposition { Canvas = new CanvasLayer { Resolution = "VGA", Fps = 10, ProgressBar = false }, Look = look, Fix = fix, Scenes = { new Scene { Kind = SceneKind.Image, Image = page, Seconds = 2 } } };
            using var renderer = new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
            var (described, drawn) = await renderer.BothAsync(5);
            Assert.NotNull(described);
            Assert.Equal(described, drawn);
            var frame = await renderer.RenderAsync(5);
            Assert.Equal(frame, await renderer.RenderAsync(5));
            return frame;
        }
        var plain = await Drawn(null);
        foreach (var (name, look, fix) in new (string, LookLayer?, PictureFix?)[]
        {
            ("highlights", new() { Highlights = -0.8 }, null), ("shadows", new() { Shadows = 0.8 }, null), ("tint", new() { Tint = 0.6 }, null),
            ("curves", new() { Curves = new LookCurves { Red = new() { new[] { 0.5, 0.65 } } } }, null),
            ("change", new() { Change = new() { new ColourChange { From = "#2563EB", To = "#14B8A6" } } }, null),
            ("grey", new() { Grey = new GreyMix { Tint = "brown" } }, null),
            ("match", null, new() { Match = warm }), ("dark", null, new() { Key = "dark" }), ("bright", null, new() { Key = "bright", KeySoft = 0.2 }),
        })
        {
            var made = await Drawn(look, fix);
            Assert.True(made.Where((v, i) => Math.Abs(v - plain[i]) > 6).Count() > 1500, name + " changes nothing that can be seen");
        }
    }

    [Fact]
    public void Mistakes_in_the_new_settings_are_named_plainly()
    {
        string file = File("a.png", 4, 4, (_, _) => (1, 2, 3, 255));
        List<string> Wrong(Action<Scene> set)
        {
            var s = new Scene { Kind = SceneKind.Card, Title = "Colour", Seconds = 2 };
            set(s);
            return new VideoComposition { Scenes = { s } }.Validate().Where(m => m.Contains("look", StringComparison.Ordinal) || m.Contains("fix", StringComparison.Ordinal)).ToList();
        }
        void Says(string words, Action<Scene> set) => Assert.Contains(words, Assert.Single(Wrong(set)), StringComparison.Ordinal);
        Says("look.shadows\" must be -1 to 1", s => s.Look = new LookLayer { Shadows = 2 });
        Says("look.highlights\" must be -1 to 1", s => s.Look = new LookLayer { Highlights = -3 });
        Says("look.tint\" must be -1 to 1", s => s.Look = new LookLayer { Tint = 1.2 });
        Says("look.curves.red\" must be 1 to 16 points [in, out]", s => s.Look = new LookLayer { Curves = new LookCurves { Red = new() { new[] { 0.5, 1.4 } } } });
        Says("look.curves.all\": two points have the same first number", s => s.Look = new LookLayer { Curves = new LookCurves { All = new() { new[] { 0.5, 0.4 }, new[] { 0.5, 0.6 } } } });
        Says("look.change 1.to\" must be a colour like", s => s.Look = new LookLayer { Change = new() { new ColourChange { From = "#2563EB", To = "sea" } } });
        Says("is nearly a grey, and greys are left as they are", s => s.Look = new LookLayer { Change = new() { new ColourChange { From = "#64748B", To = "#14B8A6" } } });
        Says("look.change 1.range\" must be 5 to 120 degrees", s => s.Look = new LookLayer { Change = new() { new ColourChange { From = "#2563EB", To = "#14B8A6", Range = 300 } } });
        Says("look.grey.red\" must be 0 to 1", s => s.Look = new LookLayer { Grey = new GreyMix { Red = 2 } });
        Says("look.grey.tint\" must be \"brown\", \"blue\" or a colour", s => s.Look = new LookLayer { Grey = new GreyMix { Tint = "old" } });
        Says("or \"dark\" or \"bright\" for the dark or bright parts", s => s.Fix = new PictureFix { Key = "purple" });
        Says("are for the key \"dark\" or \"bright\"", s => s.Fix = new PictureFix { Key = "green", KeyFrom = 0.1 });
        Says("fix.keySoft\" must be above 0", s => s.Fix = new PictureFix { Key = "dark", KeySoft = 0 });
        Says("fix.matchStrength\" must be 0 to 1", s => s.Fix = new PictureFix { Match = file, MatchStrength = 2 });
        Assert.Empty(Wrong(s => { s.Look = new LookLayer { Shadows = 1, Highlights = -1, Tint = -1, Grey = new GreyMix() }; s.Fix = new PictureFix { Key = "dark", KeyFrom = 0.1, KeySoft = 1, Match = file }; }));
    }

    [Fact]
    public void The_picture_to_match_is_one_of_the_videos_files()
    {
        var c = new VideoComposition
        {
            Fix = new PictureFix { Match = "a.png" },
            Scenes = { new Scene { Kind = SceneKind.Image, Image = "p.png", Fix = new PictureFix { Match = "b.png" }, Elements = new() { new Element { Type = ElementType.Image, Image = "q.png", Fix = new PictureFix { Match = "c.png" } } } } },
        };
        Assert.Equal(new[] { "a.png", "b.png", "c.png" }, CompositionFiles.Of(c).Where(f => f.What.Contains("colours are matched", StringComparison.Ordinal)).Select(f => f.Path).OrderBy(p => p, StringComparer.Ordinal));
        // A picture that has changed since is matched again.
        string file = File("like.png", 4, 4, (_, _) => (200, 100, 50, 255));
        var fix = new PictureFix { Match = file };
        string was = fix.Signature;
        System.IO.File.SetLastWriteTimeUtc(file, new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        Assert.NotEqual(was, fix.Signature);
        Assert.True(fix.Any);
        Assert.False(new PictureFix { Match = file, MatchStrength = 0 }.Any);
    }
}
